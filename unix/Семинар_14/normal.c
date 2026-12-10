#include <errno.h>
#include <math.h>
#include <pthread.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

/*
 * Контрольное задание 3.
 *
 * f(x) = exp(-x^2/2) / sqrt(2*pi)
 *
 * Как в контрольном задании 2, pi и exp(-x^2/2) считаются рядами.
 * Здесь это делают два потока pthread, а не процессы. Ряды останавливаются
 * по заданной точности EPS, а не по сигналу.
 *
 * Потоки ничего не блокируют друг у друга во время счёта: у каждого своя
 * локальная сумма, общих мьютексов в цикле нет. Барьер стоит только после
 * того, как оба ряда уже сошлись. Итог считается в main после pthread_join.
 */

/* Относительная точность. double хранит около 16 знаков, меньшие члены
 * сумму уже не меняют. */
#define EPS 1e-16

/* На macOS в pthread нет pthread_barrier_t. Ниже — та же схема
 * (мьютекс + условная переменная) и те же функции barrier_*.
 * На Linux используется барьер из библиотеки pthread. */
#if defined(__APPLE__)

struct barrier {
	pthread_mutex_t mutex;
	pthread_cond_t cond;
	unsigned total;   /* сколько потоков должны подойти */
	unsigned waiting; /* сколько уже ждут */
};

static struct barrier barrier;

static int barrier_init(unsigned total)
{
	barrier.total = total;
	barrier.waiting = 0;
	if (pthread_mutex_init(&barrier.mutex, NULL) != 0)
		return -1;
	if (pthread_cond_init(&barrier.cond, NULL) != 0)
		return -1;
	return 0;
}

/* Последний пришедший поток будит остальных. Барьер одноразовый:
 * после прохода waiting снова 0, повторно его не используем. */
static void barrier_wait(void)
{
	pthread_mutex_lock(&barrier.mutex);
	barrier.waiting++;
	if (barrier.waiting == barrier.total) {
		barrier.waiting = 0;
		pthread_cond_broadcast(&barrier.cond);
	} else {
		while (barrier.waiting != 0)
			pthread_cond_wait(&barrier.cond, &barrier.mutex);
	}
	pthread_mutex_unlock(&barrier.mutex);
}

static void barrier_destroy(void)
{
	pthread_mutex_destroy(&barrier.mutex);
	pthread_cond_destroy(&barrier.cond);
}

#else

static pthread_barrier_t barrier;

static int barrier_init(unsigned total)
{
	return pthread_barrier_init(&barrier, NULL, total);
}

static void barrier_wait(void)
{
	/* 0 — обычный выход, PTHREAD_BARRIER_SERIAL_THREAD — выход
	 * одного из потоков. Оба значения означают успех. */
	int rc = pthread_barrier_wait(&barrier);
	if (rc != 0 && rc != PTHREAD_BARRIER_SERIAL_THREAD) {
		fprintf(stderr, "pthread_barrier_wait: %s\n", strerror(rc));
		exit(EXIT_FAILURE);
	}
}

static void barrier_destroy(void)
{
	pthread_barrier_destroy(&barrier);
}

#endif

/* x задаётся в main до pthread_create, потоки только читают его. */
static double x_value;

/* Пишет только поток pi, читает main после join. */
static double pi_value;
static long pi_terms;

/* Пишет только поток exp, читает main после join. */
static double exp_value;
static long exp_terms;

/*
 * pi по формуле Мэчина:
 *
 *     pi = 16*arctg(1/5) - 4*arctg(1/239)
 *     arctg(z) = z - z^3/3 + z^5/5 - z^7/7 + ...
 *
 * Оба ряда суммируются в одном цикле. Очередная степень получается из
 * предыдущей умножением на z^2, без pow.
 * Цикл кончается, когда оба текущих члена меньше EPS относительно своих сумм.
 */
static void *thread_pi(void *arg)
{
	double p5 = 1.0 / 5.0;
	double p239 = 1.0 / 239.0;
	const double q5 = p5 * p5;
	const double q239 = p239 * p239;
	double s5 = 0.0, s239 = 0.0;
	long n = 0;

	(void)arg;
	printf("  [поток pi]  id=%lu: начинаю ряд\n",
	       (unsigned long)pthread_self());

	for (;;) {
		double sign = (n % 2 == 0) ? 1.0 : -1.0;
		double t5 = sign * p5 / (2.0 * n + 1.0);
		double t239 = sign * p239 / (2.0 * n + 1.0);

		s5 += t5;
		s239 += t239;
		n++;

		/* На первом шаге сумма ещё равна члену, |t| < EPS*|s| ложно,
		 * поэтому первый член всегда остаётся. */
		if (fabs(t5) <= EPS * fabs(s5) && fabs(t239) <= EPS * fabs(s239))
			break;

		p5 *= q5;
		p239 *= q239;
	}

	pi_value = 16.0 * s5 - 4.0 * s239;
	pi_terms = n;
	printf("  [поток pi]  ряд сошёлся, членов: %ld, жду второй поток на барьере\n",
	       pi_terms);

	/* Счёт уже закончен. Барьер только синхронизирует потоки между собой:
	 * ни один не завершится, пока второй тоже не дойдёт сюда. */
	barrier_wait();
	printf("  [поток pi]  барьер пройден\n");
	return NULL;
}

/*
 * exp(-t), t = x^2/2 >= 0.
 *
 * Знакопеременный ряд 1 - t + t^2/2! - ... при больших t теряет точность,
 * поэтому считаем ряд с положительными членами и берём обратную величину:
 *
 *     exp(-t) = 1 / exp(t) = 1 / (1 + t + t^2/2! + t^3/3! + ...)
 *
 * Факториал отдельно не считается: каждый член получается из предыдущего
 *     t^n/n! = t^(n-1)/(n-1)! * t / n.
 */
static void *thread_exp(void *arg)
{
	double t = x_value * x_value / 2.0;
	double term = 1.0; /* t^0 / 0! */
	double sum = 1.0;
	long n = 0;

	(void)arg;
	printf("  [поток exp] id=%lu: начинаю ряд, t=x^2/2=%g\n",
	       (unsigned long)pthread_self(), t);

	for (;;) {
		double next_term = term * t / (n + 1.0);

		/* Член уже не меняет сумму в пределах EPS — ряд сошёлся.
		 * next_term == 0 бывает при t = 0 и при исчезновении степени. */
		if (!isfinite(next_term) || fabs(next_term) <= EPS * sum)
			break;

		term = next_term;
		sum += term;
		n++;
	}

	/* При очень большом |x| сумма exp(t) переполняет double.
	 * Тогда exp(-t) в double равен нулю. */
	exp_value = isfinite(sum) ? 1.0 / sum : 0.0;
	exp_terms = n + 1; /* начальная единица тоже член ряда */
	printf("  [поток exp] ряд сошёлся, членов: %ld, жду второй поток на барьере\n",
	       exp_terms);

	barrier_wait();
	printf("  [поток exp] барьер пройден\n");
	return NULL;
}

static void fail_pthread(const char *what, int rc)
{
	fprintf(stderr, "%s: %s\n", what, strerror(rc));
	exit(EXIT_FAILURE);
}

/* x из аргумента командной строки или с клавиатуры. */
static int parse_x(int argc, char *argv[], double *x)
{
	char buf[128];
	const char *s;
	char *end;

	if (argc > 2) {
		fprintf(stderr, "Использование: %s [x]\n", argv[0]);
		return -1;
	}
	if (argc == 2) {
		s = argv[1];
	} else {
		printf("Введите x: ");
		fflush(stdout);
		if (fgets(buf, sizeof buf, stdin) == NULL)
			return -1;
		s = buf;
	}

	errno = 0;
	*x = strtod(s, &end);
	while (*end == ' ' || *end == '\t' || *end == '\n')
		end++;
	if (end == s || *end != '\0' || errno == ERANGE || !isfinite(*x)) {
		fprintf(stderr, "Некорректное значение x: %s\n", s);
		return -1;
	}
	return 0;
}

int main(int argc, char *argv[])
{
	pthread_t th_pi, th_exp;
	int rc;
	double f, check;

	if (parse_x(argc, argv, &x_value) < 0)
		return EXIT_FAILURE;

	/* Барьер на 2 рабочих потока. main в нём не участвует:
	 * он дождётся обоих через pthread_join. */
	if (barrier_init(2) != 0) {
		fprintf(stderr, "не удалось создать барьер\n");
		return EXIT_FAILURE;
	}

	printf("[main] x=%g, создаю два потока\n", x_value);

	/* Оба потока создаются до join, поэтому ряды идут параллельно. */
	rc = pthread_create(&th_pi, NULL, thread_pi, NULL);
	if (rc != 0)
		fail_pthread("pthread_create(pi)", rc);
	rc = pthread_create(&th_exp, NULL, thread_exp, NULL);
	if (rc != 0)
		fail_pthread("pthread_create(exp)", rc);

	rc = pthread_join(th_pi, NULL);
	if (rc != 0)
		fail_pthread("pthread_join(pi)", rc);
	rc = pthread_join(th_exp, NULL);
	if (rc != 0)
		fail_pthread("pthread_join(exp)", rc);

	barrier_destroy();

	/* Оба значения уже записаны: join гарантирует, что потоки завершились. */
	f = exp_value / sqrt(2.0 * pi_value);

	/* Библиотечные exp и M_PI — только сверка, в расчёте f они не участвуют. */
	check = exp(-x_value * x_value / 2.0) / sqrt(2.0 * M_PI);

	printf("\nРезультаты:\n");
	printf("  pi          = %.17g  (членов ряда: %ld)\n", pi_value, pi_terms);
	printf("  exp(-x^2/2) = %.17g  (членов ряда: %ld)\n", exp_value, exp_terms);
	printf("  f(%g) = %.17g\n", x_value, f);
	printf("\nПроверка по libm: f(%g) = %.17g, разница %.3g\n",
	       x_value, check, fabs(f - check));
	return EXIT_SUCCESS;
}

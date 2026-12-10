/*
 * Серверные процедуры PI и EXP_NEG.
 *
 * Каркас файла создан командой
 *     rpcgen -a -C normal.x
 * Имена pi_1_svc и exp_neg_1_svc, номер версии _1 и типы аргументов
 * задаёт этот шаблон: их ждёт диспетчер из normal_svc.c.
 *
 * main(), регистрация в rpcbind и цикл svc_run лежат в normal_svc.c.
 * Этот файл rpcgen при обычной сборке не перезаписывает.
 *
 * Возвращать нужно указатель на память, которая переживёт return:
 * каркас сразу после возврата упакует результат в XDR. Поэтому result
 * объявлен static. svc_run обслуживает запросы по одному, вторая
 * процедура не затрёт буфер первой, пока ответ не отправлен.
 */

#include <math.h>
#include <stdio.h>
#include <rpc/rpc.h>

#include "normal.h"

/* Относительная точность. double хранит около 16 знаков, меньшие
 * члены сумму уже не меняют. */
#define EPS 1e-16

/*
 * pi по формуле Мэчина (та же, что в заданиях 2 и 3; ряд есть в статье
 * по ссылке из условия):
 *
 *     pi = 16*arctg(1/5) - 4*arctg(1/239)
 *     arctg(z) = z - z^3/3 + z^5/5 - z^7/7 + ...
 *
 * Ряд Лейбница сходится слишком медленно, здесь хватает нескольких членов.
 * Оба арктангенса суммируются в одном цикле. Очередная степень получается
 * из предыдущей умножением на z^2, без pow.
 */
static series compute_pi(void)
{
	double p5 = 1.0 / 5.0;
	double p239 = 1.0 / 239.0;
	const double q5 = p5 * p5;
	const double q239 = p239 * p239;
	double s5 = 0.0, s239 = 0.0;
	int n = 0;
	series result;

	for (;;) {
		double sign = (n % 2 == 0) ? 1.0 : -1.0;
		double t5 = sign * p5 / (2.0 * n + 1.0);
		double t239 = sign * p239 / (2.0 * n + 1.0);

		s5 += t5;
		s239 += t239;
		n++;

		/* На первом шаге сумма равна члену, |t| < EPS*|s| ещё ложно,
		 * поэтому первый член всегда остаётся. */
		if (fabs(t5) <= EPS * fabs(s5) && fabs(t239) <= EPS * fabs(s239))
			break;

		p5 *= q5;
		p239 *= q239;
	}

	result.value = 16.0 * s5 - 4.0 * s239;
	result.terms = n;
	return result;
}

/*
 * exp(-t), t = x^2/2 >= 0.
 *
 * В условии приведены оба ряда:
 *     e^t  = 1 + t + t^2/2! + t^3/3! + ...
 *     e^-t = 1 - t + t^2/2! - t^3/3! + ...
 *     e^-t = 1 / e^t
 *
 * Знакопеременный ряд при большом t теряет точность: члены вырастают
 * до огромных чисел, а ответ близок к нулю. Поэтому считается ряд
 * с положительными членами, и берётся обратная величина, как в третьей
 * формуле на картинке задания.
 *
 * Факториал отдельно не считается. Каждый член получается из предыдущего:
 *     t^n/n! = t^(n-1)/(n-1)! * t / n.
 */
static series compute_exp_neg(double x)
{
	double t = x * x / 2.0;
	double term = 1.0; /* t^0 / 0! */
	double sum = 1.0;
	int n = 0;
	series result;

	for (;;) {
		double next_term = term * t / (n + 1.0);

		/* Член уже не меняет сумму в пределах EPS — ряд сошёлся.
		 * next_term == 0 бывает при t = 0. Нечисло или бесконечность —
		 * степень вышла за диапазон double, дальше суммировать нельзя. */
		if (!isfinite(next_term) || fabs(next_term) <= EPS * sum)
			break;

		term = next_term;
		sum += term;
		n++;
	}

	/* При очень большом |x| сумма exp(t) переполняет double.
	 * Тогда exp(-t) в double равен нулю. */
	result.value = isfinite(sum) ? 1.0 / sum : 0.0;
	result.terms = n + 1; /* начальная единица тоже член ряда */
	return result;
}

series *
pi_1_svc(void *argp, struct svc_req *rqstp)
{
	static series result;

	/* У процедуры PI в normal.x аргумента нет: argp пустой.
	 * rqstp описывает сам RPC-запрос, для ряда он не нужен. */
	(void)argp;
	(void)rqstp;

	result = compute_pi();
	printf("  [сервер PI] членов ряда: %d, значение %.17g\n",
	       result.terms, result.value);
	fflush(stdout);
	return &result;
}

series *
exp_neg_1_svc(double *argp, struct svc_req *rqstp)
{
	static series result;

	(void)rqstp;

	/* argp — указатель на double, который прислал клиент (точка x). */
	result = compute_exp_neg(*argp);
	printf("  [сервер EXP_NEG] x=%g, членов ряда: %d, значение %.17g\n",
	       *argp, result.terms, result.value);
	fflush(stdout);
	return &result;
}

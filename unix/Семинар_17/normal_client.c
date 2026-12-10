/*
 * Клиент плотности нормального распределения.
 *
 *     f(x) = exp(-x^2/2) / sqrt(2 * pi)
 *
 * Каркас файла создан командой
 *     rpcgen -a -C normal.x
 * Шаблон сам открывал соединение (clnt_create) и вызывал обе процедуры.
 * Здесь то же самое, только x читается из аргумента или с клавиатуры,
 * а по двум ответам считается f(x).
 *
 * pi и exp(-x^2/2) приходят с сервера. Корень в знаменателе считается
 * локально: по условию удалёнными должны быть только эти две величины.
 *
 * Заглушки pi_1 и exp_neg_1 лежат в normal_clnt.c. Каждая возвращает
 * указатель на свой static-буфер. Следующий вызов той же функции
 * перезапишет его, поэтому значение копируется сразу.
 *
 * Запуск: ./normal_client [хост] [x]
 * Хост по умолчанию — localhost. Сервер к этому моменту уже должен работать,
 * а rpcbind — быть запущен: через него clnt_create узнаёт порт сервера.
 */

#include <errno.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <rpc/rpc.h>

#include "normal.h"

/* Строка целиком — число. Иначе это имя хоста, а не точка x. */
static int parse_double(const char *s, double *x)
{
	char *end;

	errno = 0;
	*x = strtod(s, &end);
	while (*end == ' ' || *end == '\t' || *end == '\n')
		end++;
	if (end == s || *end != '\0' || errno == ERANGE || !isfinite(*x))
		return -1;
	return 0;
}

static int read_x(double *x)
{
	char buf[128];

	printf("Введите x: ");
	fflush(stdout);
	if (fgets(buf, sizeof buf, stdin) == NULL) {
		fprintf(stderr, "Не удалось прочитать x\n");
		return -1;
	}
	if (parse_double(buf, x) < 0) {
		fprintf(stderr, "Некорректное значение x: %s", buf);
		return -1;
	}
	return 0;
}

int main(int argc, char *argv[])
{
	/* clnt_create и clnt_pcreateerror принимают char *, не const char *. */
	char *host = "localhost";
	double x;
	CLIENT *client;
	series *pi_res;
	series *exp_res;
	double pi, exp_neg;
	int pi_terms, exp_terms;
	double f, check;

	if (argc > 3) {
		fprintf(stderr, "Использование: %s [хост] [x]\n", argv[0]);
		return EXIT_FAILURE;
	}

	if (argc == 1) {
		if (read_x(&x) < 0)
			return EXIT_FAILURE;
	} else if (argc == 2) {
		/* Один аргумент: число — это x на localhost, иначе имя хоста. */
		if (parse_double(argv[1], &x) < 0) {
			host = argv[1];
			if (read_x(&x) < 0)
				return EXIT_FAILURE;
		}
	} else {
		host = argv[1];
		if (parse_double(argv[2], &x) < 0) {
			fprintf(stderr, "Некорректное значение x: %s\n", argv[2]);
			return EXIT_FAILURE;
		}
	}

	/*
	 * "tcp" — тот же транспорт, что регистрирует normal_server.
	 * clnt_create спрашивает rpcbind на хосте и открывает соединение.
	 * В шаблоне rpcgen здесь стояло "udp"; TCP выбран как в семинаре 15:
	 * ответ не теряется, если он не уложился в одну датаграмму.
	 */
	client = clnt_create(host, NORMALPROG, NORMALVERS, "tcp");
	if (client == NULL) {
		clnt_pcreateerror(host);
		return EXIT_FAILURE;
	}

	printf("[клиент] хост=%s, x=%g, вызываю удалённые процедуры\n", host, x);

	pi_res = pi_1(NULL, client);
	if (pi_res == NULL) {
		clnt_perror(client, "PI");
		clnt_destroy(client);
		return EXIT_FAILURE;
	}
	pi = pi_res->value;
	pi_terms = pi_res->terms;

	exp_res = exp_neg_1(&x, client);
	if (exp_res == NULL) {
		clnt_perror(client, "EXP_NEG");
		clnt_destroy(client);
		return EXIT_FAILURE;
	}
	exp_neg = exp_res->value;
	exp_terms = exp_res->terms;

	clnt_destroy(client);

	/* Оба значения уже скопированы из буферов заглушек. */
	f = exp_neg / sqrt(2.0 * pi);

	/* Библиотечные exp и M_PI — только сверка, в расчёте f они не участвуют. */
	check = exp(-x * x / 2.0) / sqrt(2.0 * M_PI);

	printf("\nРезультаты:\n");
	printf("  pi          = %.17g  (членов ряда: %d)\n", pi, pi_terms);
	printf("  exp(-x^2/2) = %.17g  (членов ряда: %d)\n", exp_neg, exp_terms);
	printf("  f(%g) = %.17g\n", x, f);
	printf("\nПроверка по libm: f(%g) = %.17g, разница %.3g\n",
	       x, check, fabs(f - check));
	return EXIT_SUCCESS;
}

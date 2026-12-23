/*
 * Сервер калькулятора: четыре процедуры ADD, SUB, MUL, DIV.
 *
 * Имена add_1_svc и остальные задаёт rpcgen по calc.x:
 *   add      — имя процедуры в нижнем регистре;
 *   _1       — номер версии CALCVERS;
 *   _svc     — серверная сторона.
 * Их вызывает диспетчер из calc_svc.c. main(), регистрация в rpcbind
 * и цикл svc_run тоже лежат там, этот файл rpcgen не перезаписывает.
 *
 * Возвращать нужно указатель на память, которая переживёт return:
 * каркас сразу после возврата упакует результат в XDR. Локальная
 * переменная к тому моменту уже была бы уничтожена, поэтому буфер static.
 */

#include <stdio.h>
#include <rpc/rpc.h>

#include "calc.h"

/*
 * Успешный ответ. status = 0 значит, что value можно показывать.
 * Один static на все удачные процедуры: svc_run обслуживает запросы
 * по одному, следующий вызов начнётся только после отправки ответа.
 */
static calc_res *ok_result(double value)
{
	static calc_res result;

	result.value = value;
	result.status = 0;
	return &result;
}

/*
 * Деление на ноль. Клиент смотрит не на value, а на status = 1
 * и пишет на индикаторе «Деление на 0».
 */
static calc_res *div_zero(void)
{
	static calc_res result;

	result.value = 0.0;
	result.status = 1;
	return &result;
}

/* argp указывает на два числа, которые прислал клиент: a и b. */
calc_res *
add_1_svc(calc_args *argp, struct svc_req *rqstp)
{
	/* rqstp описывает сам RPC-запрос, для сложения он не нужен. */
	(void)rqstp;
	printf("  [сервер ADD] %g + %g\n", argp->a, argp->b);
	fflush(stdout); /* строка видна сразу, не ждёт заполнения буфера */
	return ok_result(argp->a + argp->b);
}

calc_res *
sub_1_svc(calc_args *argp, struct svc_req *rqstp)
{
	(void)rqstp;
	printf("  [сервер SUB] %g - %g\n", argp->a, argp->b);
	fflush(stdout);
	return ok_result(argp->a - argp->b);
}

calc_res *
mul_1_svc(calc_args *argp, struct svc_req *rqstp)
{
	(void)rqstp;
	printf("  [сервер MUL] %g * %g\n", argp->a, argp->b);
	fflush(stdout);
	return ok_result(argp->a * argp->b);
}

calc_res *
div_1_svc(calc_args *argp, struct svc_req *rqstp)
{
	(void)rqstp;

	/* На ноль делить нельзя: ответ уходит со status = 1, без частного. */
	if (argp->b == 0.0) {
		printf("  [сервер DIV] %g / 0 — деление на ноль\n", argp->a);
		fflush(stdout);
		return div_zero();
	}

	printf("  [сервер DIV] %g / %g\n", argp->a, argp->b);
	fflush(stdout);
	return ok_result(argp->a / argp->b);
}

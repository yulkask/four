/*
 * Калькулятор, семинар 19. Спецификация для rpcgen.
 *
 * Клиент на Qt только набирает два числа и знак. Само действие
 * выполняется одной из четырёх удалённых процедур. JSON и XML-RPC
 * не используются: это тот же ONC RPC, что в семинарах 15–17.
 *
 * status в ответе: 0 — value можно показывать, 1 — деление на ноль.
 * Номер 0x20000078 — следующий свободный в пользовательском диапазоне
 * portmapper после семинаров 15–16 и 17.
 */

struct calc_args {
	double a;
	double b;
};

struct calc_res {
	double value;
	int status;
};

program CALCPROG {
	version CALCVERS {
		calc_res ADD(calc_args) = 1;
		calc_res SUB(calc_args) = 2;
		calc_res MUL(calc_args) = 3;
		calc_res DIV(calc_args) = 4;
	} = 1;
} = 0x20000078;

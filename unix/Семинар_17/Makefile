# Контрольное задание 4.
#
# Шаблоны клиента и сервера получены так:
#     rpcgen -a -C normal.x
# Ключ -a создаёт normal_client.c и normal_server.c. На классическом
# Sun RPC вместе с ними появляется Makefile; rpcgen из macOS его не пишет,
# поэтому сборка описана здесь.
#
# Повторный rpcgen -a затёр бы уже заполненные шаблоны. При сборке
# вызывается rpcgen -C: он обновляет только заглушки
# normal.h, normal_clnt.c, normal_svc.c и normal_xdr.c.
#
# RPC_SVC_FG не даёт сгенерированному main уйти в фон: сервер остаётся
# в терминале, пока его не остановят Ctrl+C.
# Предупреждения ниже относятся к коду, который пишет сам rpcgen
# (приведение xdr_* к xdrproc_t и старые прототипы).

CC = cc
CFLAGS = -std=gnu11 -Wall -Wextra -DRPC_SVC_FG \
	-Wno-incompatible-function-pointer-types \
	-Wno-cast-function-type-mismatch \
	-Wno-deprecated-non-prototype \
	-Wno-pointer-sign \
	-Wno-unused-parameter
LDLIBS = -lm

.PHONY: all clean

all: normal_client normal_server

normal.h normal_clnt.c normal_svc.c normal_xdr.c: normal.x
	rpcgen -C normal.x

normal_client: normal_client.c normal_clnt.c normal_xdr.c normal.h
	$(CC) $(CFLAGS) -o $@ normal_client.c normal_clnt.c normal_xdr.c $(LDLIBS)

normal_server: normal_server.c normal_svc.c normal_xdr.c normal.h
	$(CC) $(CFLAGS) -o $@ normal_server.c normal_svc.c normal_xdr.c $(LDLIBS)

clean:
	rm -f normal.h normal_clnt.c normal_svc.c normal_xdr.c \
		normal_client normal_server

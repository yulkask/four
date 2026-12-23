# Сервер калькулятора и заглушки rpcgen.
#
# Шаблоны можно получить так: rpcgen -a -C calc.x
# Повторный rpcgen -a затёр бы calc_server.c, поэтому при сборке
# вызывается rpcgen -C: он обновляет только calc.h, calc_clnt.c,
# calc_svc.c и calc_xdr.c.
#
# RPC_SVC_FG оставляет сервер в терминале. Окно собирает цель gui
# через qmake (проект calculator.pro).

CC = cc
CFLAGS = -std=gnu11 -Wall -Wextra -DRPC_SVC_FG \
	-Wno-incompatible-function-pointer-types \
	-Wno-cast-function-type-mismatch \
	-Wno-deprecated-non-prototype \
	-Wno-pointer-sign \
	-Wno-unused-parameter

QT_PREFIX := $(shell brew --prefix qtbase 2>/dev/null)
QMAKE := $(QT_PREFIX)/bin/qmake
ifeq ($(QT_PREFIX),)
QMAKE := $(shell command -v qmake6 || command -v qmake)
endif

.PHONY: all gui clean

all: calc_server

calc.h calc_clnt.c calc_svc.c calc_xdr.c: calc.x
	rpcgen -C calc.x

calc_server: calc_server.c calc_svc.c calc_xdr.c calc.h
	$(CC) $(CFLAGS) -o $@ calc_server.c calc_svc.c calc_xdr.c

gui: calc.h calc_clnt.c calc_xdr.c
	$(QMAKE) -o Makefile.qt calculator.pro
	$(MAKE) -f Makefile.qt

clean:
	rm -rf calc.h calc_clnt.c calc_svc.c calc_xdr.c calc_server \
		calculator calculator.app build
	if [ -f Makefile.qt ]; then $(MAKE) -f Makefile.qt clean; fi
	rm -f Makefile.qt .qmake.stash moc_predefs.h moc_calculator.cpp *.o

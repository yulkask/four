# Приложение Qt Widgets. В Qt Creator открывать этот файл.
# Заглушки calc.h, calc_clnt.c и calc_xdr.c создаёт `make` из calc.x.
# Их править не нужно. Сервер в этот проект не входит: он собирается
# отдельно, иначе в одном процессе оказались бы и окно, и svc_run.

QT += widgets
CONFIG += c++17 warn_on
# Обычный исполняемый файл ./calculator, а не каталог .app.
CONFIG -= app_bundle
TEMPLATE = app
TARGET = calculator
OBJECTS_DIR = build
MOC_DIR = build

SOURCES += main.cpp calculator.cpp calc_clnt.c calc_xdr.c
HEADERS += calculator.h calc.h

# Предупреждения относятся к коду rpcgen, не к окну.
QMAKE_CFLAGS += \
	-Wno-incompatible-function-pointer-types \
	-Wno-cast-function-type-mismatch \
	-Wno-deprecated-non-prototype \
	-Wno-pointer-sign \
	-Wno-unused-parameter

# В Linux функции RPC иногда лежат в libnsl. На macOS они в libc.
unix:!macx: LIBS += -lnsl

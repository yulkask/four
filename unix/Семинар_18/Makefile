# На macOS заголовки PCRE 8 лежат в Homebrew: системный pcre.h уже убран.
# На Linux достаточно -lpcre, если установлен пакет libpcre.

PCRE_PREFIX := $(shell brew --prefix pcre 2>/dev/null)

CC = gcc
CFLAGS = -Wall -Wextra
LDFLAGS =
LDLIBS = -lpcre

ifneq ($(PCRE_PREFIX),)
CFLAGS += -I$(PCRE_PREFIX)/include
LDFLAGS += -L$(PCRE_PREFIX)/lib -Wl,-rpath,$(PCRE_PREFIX)/lib
endif

.PHONY: all clean

all: correct

correct: correct.c
	$(CC) $(CFLAGS) -o $@ correct.c $(LDFLAGS) $(LDLIBS)

clean:
	rm -f correct

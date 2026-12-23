shell23: shell.cpp commands.cpp commands.h
	$(CXX) -std=c++17 -Wall -Wextra -Wpedantic -O2 shell.cpp commands.cpp -o shell23

.PHONY: test clean
test: shell23
	sh test.sh
clean:
	rm -f shell23

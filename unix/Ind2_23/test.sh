#!/bin/sh
set -eu
shell="$PWD/shell23"
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
cd "$tmp"
export HOME="$PWD"
cat > script <<'SCRIPT'
mkdir "a b"
cd "a b"
touch .hidden
ls -lai | grep -c .hidden
export X=one
while test "$X" = one; do
    if [ -f .hidden ]; then
        echo "${X}|ok"
        rm .hidden
    else
        echo error
    fi
    export X=two
done
if test -f .hidden
then
    echo error
else
    echo "$X"
fi
cd
rmdir "a b"
test -d "a b"
echo $?
seq 100000 | tail -n 2 | head -n 1
echo '$HOME'
exit
echo error
SCRIPT
"$shell" script > actual
printf '%s\n' 1 'one|ok' two 1 99999 '$HOME' > expected
diff -u expected actual
test ! -d "a b"
printf 'a\nb\nc' > sample
printf 'tail -2 sample\n' | "$shell" > actual
printf 'b\nc' > expected
cmp expected actual
for line in 'echo x |' 'if test -f x' 'rm absent' 'cd absent' 'no_such_cmd_23'; do
    if printf '%s\n' "$line" | "$shell" 2> err; then exit 1; fi
    test -s err
done
printf 'free\n' | "$shell" | grep -q 'Mem:'
echo 'Проверки пройдены'

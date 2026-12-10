// Задание 1. Неизменяемый стек на односвязном списке.
// функциональный

const empty = Object.freeze({ tag: "empty" });

const cons = (value, next) => Object.freeze({ tag: "cons", value, next });

const isEmpty = (stack) => stack.tag === "empty";

const push = (value, stack) => cons(value, stack);

const peek = (stack) => (isEmpty(stack) ? null : stack.value);

const pop = (stack) =>
    isEmpty(stack) ? null : Object.freeze({ value: stack.value, stack: stack.next });

const show = (stack) =>
    isEmpty(stack) ? "[]" : String(peek(stack)) + " :: " + show(pop(stack).stack);

const s0 = empty;
const s1 = push(1, s0);
const s2 = push(2, s1);
const popped = pop(s2);

console.log("peek s2 =", peek(s2));
console.log("pop s2 =", popped.value, show(popped.stack));
console.log("peek s1 =", peek(s1));
console.log("peek s0 =", peek(s0) === null ? "пусто" : peek(s0));
console.log("после pop s2 стек s2 всё ещё", show(s2));
console.log("pop вернул тот же объект, что s1:", popped.stack === s1);
console.log("повторный pop пустого:", pop(empty));

if (peek(s2) !== 2 || popped.value !== 2 || popped.stack !== s1) throw new Error("push/pop");
if (peek(s1) !== 1 || peek(s0) !== null || pop(empty) !== null) throw new Error("старые версии");
if (!isEmpty(pop(s1).stack)) throw new Error("один элемент");
console.log("тесты прошли");
// peek s2 => 2, pop => (2, s1), peek s1 => 1, peek s0 => пусто

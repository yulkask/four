// Задание 2. Неизменяемая очередь на двух односвязных списках.
// функциональный

const emptyList = Object.freeze({ tag: "empty" });

const cons = (value, next) => Object.freeze({ tag: "cons", value, next });

const isEmptyList = (items) => items.tag === "empty";

// Хвостовая рекурсия: аккумулятор — новый список, исходный не меняется.
const reverse = (items, acc = emptyList) =>
    isEmptyList(items) ? acc : reverse(items.next, cons(items.value, acc));

const empty = Object.freeze({ front: emptyList, back: emptyList });

const isEmpty = (queue) => isEmptyList(queue.front) && isEmptyList(queue.back);

const enqueue = (value, queue) =>
    Object.freeze({ front: queue.front, back: cons(value, queue.back) });

const normalize = (queue) =>
    isEmptyList(queue.front)
        ? Object.freeze({ front: reverse(queue.back), back: emptyList })
        : queue;

const dequeue = (queue) => {
    const ready = normalize(queue);
    if (isEmptyList(ready.front)) return null;
    return Object.freeze({
        value: ready.front.value,
        queue: Object.freeze({ front: ready.front.next, back: ready.back })
    });
};

const peek = (queue) => {
    const ready = normalize(queue);
    return isEmptyList(ready.front) ? null : ready.front.value;
};

const show = (queue) => {
    const item = dequeue(queue);
    return item === null ? "[]" : String(item.value) + " <- " + show(item.queue);
};

const q0 = empty;
const q1 = enqueue(1, q0);
const q2 = enqueue(2, q1);
const q3 = enqueue(3, q2);
const first = dequeue(q3);
const second = dequeue(first.queue);

console.log("peek q3 =", peek(q3));
console.log("dequeue q3 =", first.value, show(first.queue));
console.log("peek q4 =", peek(first.queue));
console.log("dequeue q4 =", second.value, show(second.queue));
console.log("peek q5 =", peek(second.queue));
console.log("старая q3 после извлечений всё ещё", show(q3));
console.log("повторный dequeue пустой:", dequeue(empty));

if (peek(q3) !== 1 || first.value !== 1 || peek(first.queue) !== 2) throw new Error("fifo");
if (second.value !== 2 || peek(second.queue) !== 3) throw new Error("хвост очереди");
if (show(q3) !== "1 <- 2 <- 3 <- []") throw new Error("старая версия");
const alone = enqueue(7, empty);
if (peek(alone) !== 7 || !isEmpty(dequeue(alone).queue) || dequeue(empty) !== null) {
    throw new Error("один элемент или пустая");
}

// Чередование: добавили, сняли, снова добавили. Старая версия на месте.
const fromQ2 = dequeue(q2);
const mixed = enqueue(9, fromQ2.queue);
const afterMix = dequeue(mixed);
if (fromQ2.value !== 1 || afterMix.value !== 2 || peek(afterMix.queue) !== 9) {
    throw new Error("чередование");
}
if (show(q2) !== "1 <- 2 <- []") throw new Error("старая q2");
console.log("чередование: сняли", fromQ2.value, "добавили 9, далее", afterMix.value, "и", peek(afterMix.queue));
console.log("тесты прошли");
// peek q3 => 1, затем 2, затем 3

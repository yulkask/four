# Задание 2. Неизменяемая очередь на двух односвязных списках.
# функциональный
# front — откуда забираем, back — куда кладём. Оба списка из узлов, не из list.
from dataclasses import dataclass


@dataclass(frozen=True)
class Empty:
    pass


@dataclass(frozen=True)
class Cons:
    value: object
    next: object


def _empty_list():
    return Empty()


def _is_empty(items):
    return isinstance(items, Empty)


def _cons(value, items):
    return Cons(value, items)


def _head(items):
    return items.value


def _tail(items):
    return items.next


def _reverse(items, acc=None):
    # Хвостовая рекурсия: новый аккумулятор, старый список не меняется.
    if acc is None:
        acc = _empty_list()
    if _is_empty(items):
        return acc
    return _reverse(_tail(items), _cons(_head(items), acc))


@dataclass(frozen=True)
class Queue:
    front: object
    back: object


def empty():
    return Queue(_empty_list(), _empty_list())


def is_empty(queue):
    return _is_empty(queue.front) and _is_empty(queue.back)


def enqueue(value, queue):
    # В голову back за O(1). front остаётся той же ссылкой.
    return Queue(queue.front, _cons(value, queue.back))


def _normalize(queue):
    # Переворот только когда забирать неоткуда. Каждый элемент переворачивается один раз.
    if _is_empty(queue.front):
        return Queue(_reverse(queue.back), _empty_list())
    return queue


def dequeue(queue):
    ready = _normalize(queue)
    if _is_empty(ready.front):
        return None
    rest = Queue(_tail(ready.front), ready.back)
    return (_head(ready.front), rest)


def peek(queue):
    ready = _normalize(queue)
    if _is_empty(ready.front):
        return None
    return _head(ready.front)


def show(queue):
    # Печать через dequeue строит новые очереди и не трогает переданную.
    item = dequeue(queue)
    if item is None:
        return "[]"
    value, rest = item
    return str(value) + " <- " + show(rest)


if __name__ == "__main__":
    q0 = empty()
    q1 = enqueue(1, q0)
    q2 = enqueue(2, q1)
    q3 = enqueue(3, q2)

    first, q4 = dequeue(q3)
    second, q5 = dequeue(q4)
    print("peek q3 =", peek(q3))
    print("dequeue q3 =", (first, show(q4)))
    print("peek q4 =", peek(q4))
    print("dequeue q4 =", (second, show(q5)))
    print("peek q5 =", peek(q5))
    print("старая q3 после извлечений всё ещё", show(q3))
    print("повторный dequeue пустой:", dequeue(empty()))
    # peek q3 => 1, затем 2, затем 3

    assert peek(q3) == 1 and first == 1 and peek(q4) == 2
    assert second == 2 and peek(q5) == 3
    assert show(q3) == "1 <- 2 <- 3 <- []"
    alone = enqueue(7, empty())
    assert peek(alone) == 7 and is_empty(dequeue(alone)[1])
    assert dequeue(empty()) is None

    # Чередование: добавили, сняли, снова добавили. Старая версия на месте.
    left, mid = dequeue(q2)
    mixed = enqueue(9, mid)
    nxt, tail = dequeue(mixed)
    assert left == 1 and nxt == 2 and peek(tail) == 9
    assert show(q2) == "1 <- 2 <- []"
    print("чередование: сняли", left, "добавили 9, далее", nxt, "и", peek(tail))
    print("тесты прошли")

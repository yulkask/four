# Задание 1. Неизменяемый стек на односвязном списке.
# функциональный
from dataclasses import dataclass


@dataclass(frozen=True)
class Empty:
    # Пустой стек — отдельный узел без полей. frozen запрещает присваивание.
    pass


@dataclass(frozen=True)
class Cons:
    # Узел: значение и ссылка на хвост. Хвост — это предыдущая версия стека.
    value: object
    next: object


def empty():
    return Empty()


def is_empty(stack):
    return isinstance(stack, Empty)


def push(value, stack):
    # Новый узел смотрит на старый стек. Старый объект не переписывается.
    return Cons(value, stack)


def peek(stack):
    # Только чтение вершины. Стек тот же.
    if is_empty(stack):
        return None
    return stack.value


def pop(stack):
    # Пара (вершина, хвост). Хвост и есть прежний стек, его не копируем.
    if is_empty(stack):
        return None
    return (stack.value, stack.next)


def show(stack):
    if is_empty(stack):
        return "[]"
    value, rest = pop(stack)
    return str(value) + " :: " + show(rest)


if __name__ == "__main__":
    s0 = empty()
    s1 = push(1, s0)
    s2 = push(2, s1)

    top2, after_pop = pop(s2)
    print("peek s2 =", peek(s2))
    print("pop s2 =", (top2, show(after_pop)))
    print("peek s1 =", peek(s1))
    print("peek s0 =", "пусто" if peek(s0) is None else peek(s0))
    print("после pop s2 стек s2 всё ещё", show(s2))
    print("pop вернул тот же объект, что s1:", after_pop is s1)
    print("повторный pop пустого:", pop(empty()))
    # peek s2 => 2, pop => (2, s1), peek s1 => 1, peek s0 => пусто

    assert peek(s2) == 2
    assert top2 == 2 and after_pop is s1
    assert peek(s1) == 1 and peek(s0) is None
    assert pop(s0) is None
    assert is_empty(pop(s1)[1])
    print("тесты прошли")

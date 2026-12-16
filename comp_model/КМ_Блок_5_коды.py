# -*- coding: utf-8 -*-
"""
Практика 5. Создание и интеграция разнородных моделей.

"""

from __future__ import annotations

import math
import random
from collections import deque


def task_01_single_ode() -> None:
    """Теплопроводность и слухи нельзя склеить в одну систему ОДУ."""
    print("\n=== Задача 1. Единая модель всего ===")
    rng = random.Random(42)

    # Поле температуры: явная схема для u_t = a u_xx, это не агенты.
    n = 11
    a = 0.2
    dx = 1.0
    dt = 0.1
    u = [0.0] * n
    u[n // 2] = 100.0
    r = a * dt / dx**2
    for _ in range(50):
        nxt = u[:]
        for i in range(1, n - 1):
            nxt[i] = u[i] + r * (u[i - 1] - 2 * u[i] + u[i + 1])
        u = nxt

    # Агентная модель: 30 человек, слух передаётся по ребру с вероятностью p.
    # Осреднённое ОДУ dI/dt = beta*S*I/N этого графа не повторяет.
    agents = 30
    informed = {0}
    for _ in range(20):
        fresh = set()
        for i in informed:
            for nb in ((i - 1) % agents, (i + 1) % agents):
                if nb not in informed and rng.random() < 0.25:
                    fresh.add(nb)
        informed |= fresh
    agent_share = len(informed) / agents

    # Та же идея, свёрнутая в одно ОДУ (то, что сделал студент).
    beta = 0.15
    s, i = 29 / 30, 1 / 30
    for _ in range(20):
        di = beta * s * i
        s, i = s - di, i + di
    ode_share = i

    print(f"Тепловое поле — вектор из {n} узлов, центр после расчёта {u[n // 2]:.1f} °C.")
    print(f"Доля знающих слух: агенты на кольце {agent_share:.2f}, одно ОДУ {ode_share:.2f}.")
    print("Общий код ОДУ считает уже другую модель: поле заменено узлами,")
    print("агенты — средней долей. Работающий интегратор это не склеивает обратно.")


def task_02_fmi() -> None:
    """Два FMU без master и без контракта портов — ещё не интеграция."""
    print("\n=== Задача 2. FMI-спасение ===")

    def audit(fmu: dict) -> list[str]:
        errors = []
        if fmu.get("fmi_version") not in {"2.0", "3.0"}:
            errors.append("не указана версия FMI")
        kind = fmu.get("kind")
        if kind not in {"ModelExchange", "CoSimulation"}:
            errors.append("не различены Model Exchange и Co-Simulation")
        outputs = [v for v in fmu["variables"] if v["causality"] == "output"]
        inputs = [v for v in fmu["variables"] if v["causality"] == "input"]
        if not outputs or not inputs:
            errors.append("порты не собраны в пару вход–выход — master нечего соединять")
        if any(v.get("unit") in (None, "") for v in outputs + inputs):
            errors.append("у портов не заданы единицы в modelDescription")
        if not fmu.get("master"):
            errors.append("нет master-алгоритма: файлы .fmu лежат рядом и не сопряжены")
        if kind == "CoSimulation" and not fmu.get("handles_early_return"):
            errors.append("DoStep не обрабатывает досрочный возврат и откат состояния")
        return errors

    heat = {
        "name": "heat",
        "fmi_version": "2.0",
        "kind": "ModelExchange",
        "master": False,
        "handles_early_return": False,
        "variables": [
            {"name": "T", "causality": "output", "unit": ""},
            {"name": "q", "causality": "local", "unit": "W"},
        ],
    }
    rumor = {
        "name": "rumor",
        "fmi_version": None,
        "kind": "FMU",  # студент так и написал, вида интерфейса нет
        "master": False,
        "handles_early_return": False,
        "variables": [{"name": "intensity", "causality": "local", "unit": None}],
    }
    for fmu in (heat, rumor):
        print(f"{fmu['name']}: " + "; ".join(audit(fmu)))
    print("Упаковка в FMU стандарт не закрывает: интеграция — это master,")
    print("соединение портов, инициализация и обработка событий.")


def task_03_units() -> None:
    """3600 не переводит м³/с ни в л/ч, ни в условные единицы логистики."""
    print("\n=== Задача 3. Единицы измерения ===")
    flow_m3_s = 0.002
    student = flow_m3_s * 3600
    correct_l_per_h = flow_m3_s * 1000 * 3600
    print(f"Расход {flow_m3_s} м³/с.")
    print(f"Коэффициент 3600 даёт {student:.1f} — это м³/ч, не л/ч.")
    print(f"В литрах в час: {correct_l_per_h:.0f}. Расхождение в {correct_l_per_h / student:.0f} раз.")
    logistic_unit_m3 = None  # пока не договорено, что такое «условная единица»
    print(f"Условная единица логистики = {logistic_unit_m3}: множителя не существует,")
    print("пока не зафиксировано, какой объём или какая штука за ней стоит.")


def task_04_time_sync() -> None:
    """Фиксированный шаг 1 с пропускает и внутренний шаг, и событие."""
    print("\n=== Задача 4. Синхронизация времени ===")
    event_time = 0.37
    fast_dt = 0.001
    master_dt = 1.0

    def fixed_master(horizon: float) -> list[float]:
        t, points = 0.0, []
        while t < horizon - 1e-12:
            t = round(t + master_dt, 10)
            points.append(t)
        return points

    def event_master(horizon: float, events: list[float]) -> list[float]:
        t, points = 0.0, []
        pending = sorted(events)
        while t < horizon - 1e-12:
            step = master_dt
            if pending and pending[0] - t < step:
                step = pending.pop(0) - t
            t = round(t + step, 10)
            points.append(t)
        return points

    fixed = fixed_master(2.0)
    adaptive = event_master(2.0, [event_time])
    # Быстрый сигнал периода 0.01 с. Отсчёт раз в секунду его не видит.
    samples_fine = [math.sin(2 * math.pi * k * fast_dt / 0.01) for k in range(1000)]
    sample_at_1s = math.sin(2 * math.pi * 1.0 / 0.01)
    print(f"Сетка фиксированного master: {fixed}. События {event_time} на ней нет.")
    print(f"Сетка с откатом к событию: {adaptive}.")
    print(f"За первую секунду быстрый сигнал делает {sum(x > 0.9 for x in samples_fine)} пиков,")
    print(f"а отсчёт master в момент 1 с равен {sample_at_1s:.1f}: внутренние 0,001 с стёрты.")


def task_05_logging() -> None:
    """Полный лог не равен корректности и сам сдвигает порядок событий."""
    print("\n=== Задача 5. Я всё залогировал ===")

    def run(log: bool) -> tuple[list[str], list[str]]:
        rng = random.Random(42)
        # Два события с одним штампом. Порядок задаёт случайный приоритет.
        queue = [("A", rng.random()), ("B", rng.random())]
        trace = []
        if log:
            # Журнал берёт число из того же генератора — зонд меняет опыт.
            trace.append(f"log-draw={rng.random():.4f}")
            queue = [("A", rng.random()), ("B", rng.random())]
        order = [name for name, _ in sorted(queue, key=lambda item: item[1])]
        trace.extend(order)
        return order, trace

    reference, _ = run(log=False)
    logged_order, trace = run(log=True)
    print(f"Эталон без лога, порядок событий: {reference}.")
    print(f"Тот же seed, но лог читает генератор. Порядок: {logged_order}.")
    print(f"Трасса при этом полная: {trace}.")
    print("Журнал записал уже другую траекторию. Полнота записи не делает её эталоном.")


def task_06_ontology() -> None:
    """Одинаковое имя temperature не означает одну величину."""
    print("\n=== Задача 6. Онтология на салфетке ===")
    alpha = 10.0  # Вт/(м²·К)
    t_ambient_c = 20.0
    t_surface_c = 35.0

    def flux_correct(ts, ta):
        return alpha * (ts - ta)

    # Студент соединил поля по имени: на место среды подставлена поверхность.
    flux_by_name = alpha * (t_surface_c - t_surface_c)
    # Та же ловушка со шкалой: 20 °C записали как 20 K.
    flux_wrong_scale = alpha * ((t_surface_c + 273.15) - t_ambient_c)

    print(f"Верный поток α·(Tпов − Tсреды) = {flux_correct(t_surface_c, t_ambient_c):.0f} Вт/м².")
    print(f"Склейка по имени temperature даёт {flux_by_name:.0f}: разность уничтожена.")
    print(f"Если 20 °C принять за кельвины, поток становится {flux_wrong_scale:.0f} Вт/м².")
    print("Код не падает: оба поля — числа. Ошибка только в смысле величины.")


def task_07_ml_not_adaptive() -> None:
    """Замена блока нейросетью не делает систему ни адаптивной, ни разнородной."""
    print("\n=== Задача 7. Я использовал ML, значит, модель адаптивная ===")
    # «Сеть» — замороженная аппроксимация y = 2x, обученная на [0, 1].
    # Вне отрезка она обрезает ответ и может отдать отрицательное «количество».
    weights = (2.0, 0.0)  # y = w*x + b, дальше не меняются

    def predict(x: float) -> float:
        if 0.0 <= x <= 1.0:
            return weights[0] * x + weights[1]
        return 2.0 - 5.0 * x  # за пределами обучения знак уже не держится

    new_observations = [1.5, 2.0, 2.5]
    before = weights
    for x in new_observations:
        _ = predict(x)  # только вывод, обучения нет
    after = weights
    outputs = [predict(x) for x in new_observations]
    print(f"Веса до новых данных {before}, после трёх новых точек {after}.")
    print(f"Ответы сети на {new_observations}: {outputs}.")
    print("Веса не сдвинулись — адаптации нет. Отрицательный выход ломает баланс,")
    print("который исходная формула держала. Формализм системы при этом тот же.")


def task_08_api() -> None:
    """REST без меток времени и без идемпотентности шага — не интеграция."""
    print("\n=== Задача 8. Сделал API — интеграция готова ===")

    class ModelService:
        def __init__(self) -> None:
            self.t = 0.0
            self.steps = 0

        def step(self, dt: float) -> dict:
            self.t += dt
            self.steps += 1
            return {"value": self.t, "computed_at": self.t, "steps": self.steps}

    # Повтор POST /step продвигает модель второй раз.
    service = ModelService()
    first = service.step(1.0)
    retry = service.step(1.0)
    print(f"Первый вызов шага: t={first['computed_at']}. Повтор того же запроса: t={retry['computed_at']}.")

    # Опоздавший ответ применяют как текущий.
    slow = ModelService()
    stale = slow.step(1.0)  # посчитано в модельном времени 1
    master_time = 3.0
    applied = stale["value"] if True else None  # метки нет, ответ берут как есть
    print(f"Master уже на t={master_time}, а применён ответ, посчитанный в t={stale['computed_at']}: {applied}.")

    # Падение сервиса. Политики нет — цикл просто не знает, что делать.
    def on_failure(policy: str | None) -> str:
        if policy is None:
            return "зависание: ждать ответ нечего, запасного правила нет"
        return policy

    print("Сервис недоступен:", on_failure(None))
    print("Интеграция — это метка времени, запрет второго применения шага и политика отказа.")


def task_09_balances() -> None:
    """Сошедшаяся масса не сохраняет ни энергию, ни импульс."""
    print("\n=== Задача 9. Баланс сошёлся, значит, всё верно ===")
    m_dot = 2.0  # кг/с, один и тот же расход на обоих концах стыка
    h_donor = 120_000.0  # Дж/кг, энтальпия отдающей стороны
    h_used = 50_000.0  # Дж/кг, энтальпия, которую подставила принимающая сторона
    v_donor, v_used = 3.0, 0.5  # м/с
    p_donor, area = 200_000.0, 0.01  # Па, м²

    mass_residual = m_dot - m_dot
    energy_residual = m_dot * h_donor - m_dot * h_used
    momentum_residual = (m_dot * v_donor + p_donor * area) - (m_dot * v_used + p_donor * area)

    print(f"Невязка массы: {mass_residual:.1f} кг/с.")
    print(f"Невязка энергии: {energy_residual:.0f} Вт — масса верная, энтальпия чужая.")
    print(f"Невязка импульса: {momentum_residual:.1f} Н — скорость на стыке не сшита.")
    print("Один нулевой баланс совместим с неверным интерфейсом.")


def task_10_containers() -> None:
    """Изоляция контейнера не изолирует связь через сообщения."""
    print("\n=== Задача 10. Я всё завернул в контейнеры ===")

    def publish(dt: float, horizon: float) -> list[dict]:
        n = int(round(horizon / dt))
        return [{"t": round((k + 1) * dt, 10), "value": math.sin((k + 1) * dt)} for k in range(n)]

    def consume(messages: list[dict], queue_limit: int) -> list[dict]:
        queue: deque[dict] = deque(maxlen=queue_limit)
        taken = []
        for msg in messages:
            if len(queue) == queue.maxlen:
                queue.popleft()  # брокер выкидывает старое, когда очередь полна
            queue.append(msg)
        taken.extend(queue)
        return taken

    horizon = 10.0
    coarse = consume(publish(1.0, horizon), queue_limit=5)
    fine = consume(publish(0.1, horizon), queue_limit=5)
    coarse_sum = sum(m["value"] for m in coarse)
    fine_sum = sum(m["value"] for m in fine)
    print(f"Шаг 1 с: опубликовано {len(publish(1.0, horizon))}, потребитель увидел {len(coarse)}, сумма {coarse_sum:.2f}.")
    print(f"Шаг 0,1 с: опубликовано {len(publish(0.1, horizon))}, из-за лимита очереди увидел {len(fine)}, сумма {fine_sum:.2f}.")
    print("Контейнеры память не делят, но вторая модель получила другой ряд чисел.")
    print("Брокер доставил пакеты и не согласовал шаг.")


def main() -> None:
    task_01_single_ode()
    task_02_fmi()
    task_03_units()
    task_04_time_sync()
    task_05_logging()
    task_06_ontology()
    task_07_ml_not_adaptive()
    task_08_api()
    task_09_balances()
    task_10_containers()


if __name__ == "__main__":
    main()

"""Численные решения 10 задач по системной динамике (блок 3)."""

import json
import os

import numpy as np
import matplotlib

matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.patches import FancyBboxPatch, FancyArrowPatch, Circle

plt.rcParams.update({
    "font.family": "Times New Roman",
    "font.size": 11,
    "figure.dpi": 120,
    "axes.grid": True,
    "grid.alpha": 0.28,
    "axes.unicode_minus": False,
})

ROOT = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(ROOT, "results")
os.makedirs(OUT, exist_ok=True)


def save_fig(fig, name):
    path = os.path.join(OUT, name)
    fig.tight_layout()
    fig.savefig(path, dpi=140, bbox_inches="tight", facecolor="white")
    plt.close(fig)
    return path


def draw_sd(name, stocks, flows, note):
    """Схема накопителей и потоков: stocks — подписи, flows — подписи между ними."""
    n = len(stocks)
    fig, ax = plt.subplots(figsize=(10.2, 2.6))
    ax.set_xlim(0, n)
    ax.set_ylim(0, 1)
    ax.axis("off")
    ax.set_title(note, fontsize=11, pad=2)
    xs = np.linspace(0.55, n - 0.55, n)
    for i, (x, label) in enumerate(zip(xs, stocks)):
        box = FancyBboxPatch(
            (x - 0.38, 0.32), 0.76, 0.42,
            boxstyle="square,pad=0.02",
            facecolor="#E7EEF7", edgecolor="#1F4E79", linewidth=1.4,
        )
        ax.add_patch(box)
        ax.text(x, 0.53, label, ha="center", va="center", fontsize=9, color="#1F4E79")
        if i < n - 1:
            ax.annotate(
                "",
                xy=(xs[i + 1] - 0.42, 0.53),
                xytext=(x + 0.42, 0.53),
                arrowprops=dict(arrowstyle="-|>", color="#333333", lw=1.3),
            )
            xm = (x + xs[i + 1]) / 2
            ax.add_patch(Circle((xm, 0.53), 0.045, facecolor="white", edgecolor="#333333", lw=1.1))
            ax.text(xm, 0.78, flows[i], ha="center", va="bottom", fontsize=8)
    save_fig(fig, name)


def tornado(name, title, labels, low, high, base):
    """low/high — значение KPI при −20% и +20% параметра."""
    labels = list(labels)
    effect = np.maximum(np.abs(np.array(low) - base), np.abs(np.array(high) - base))
    order = np.argsort(effect)
    labels = [labels[i] for i in order]
    low = np.array(low)[order]
    high = np.array(high)[order]
    y = np.arange(len(labels))
    fig, ax = plt.subplots(figsize=(7.2, 0.55 * len(labels) + 1.2))
    ax.barh(y, low - base, left=base, color="#1F4E79", height=0.55, label="−20%")
    ax.barh(y, high - base, left=base, color="#C65911", height=0.55, label="+20%")
    ax.axvline(base, color="#333333", lw=0.8)
    ax.set_yticks(y, labels)
    ax.set_xlabel(title)
    ax.legend(fontsize=8, loc="lower right")
    return save_fig(fig, name)


# ---------------------------------------------------------------------------
# 1. Басс
# ---------------------------------------------------------------------------

def bass_path(p, q, N=100_000, years=25, dt=0.02):
    n = int(years / dt)
    A = 0.0
    t50 = None
    ts, share, rate = [], [], []
    for i in range(n):
        P = N - A
        adoption = (p + q * A / N) * P
        A = min(N, A + adoption * dt)
        t = (i + 1) * dt
        if t50 is None and A >= 0.5 * N:
            t50 = t
        if i % 5 == 0:
            ts.append(t)
            share.append(A / N)
            rate.append(adoption)
    return {
        "t": ts,
        "share": share,
        "rate": rate,
        "t50": None if t50 is None else float(t50),
        "final": float(A / N),
    }


def task1():
    contact = 15.0
    frac = 0.02
    q = contact * frac  # 0.30
    p_base = 0.015
    base = bass_path(p_base, q)
    fracs = [0.008, 0.02, 0.05]
    sens = []
    for f in fracs:
        r = bass_path(p_base, contact * f)
        sens.append({"adoption_fraction": f, "q": contact * f, "t50": r["t50"], "share_year5": _at(r, 5)})
    # минимальная эффективность рекламы, при которой 50% достигается за 5 лет
    lo, hi = 0.0, 0.2
    for _ in range(40):
        mid = (lo + hi) / 2
        t50 = bass_path(mid, q, years=8)["t50"]
        if t50 is not None and t50 <= 5:
            hi = mid
        else:
            lo = mid
    p_star = hi
    budget_curve = []
    for p in [0.005, 0.01, 0.015, 0.03, 0.06]:
        r = bass_path(p, q)
        budget_curve.append({"p": p, "t50": r["t50"], "share5": _at(r, 5)})

    fig, ax = plt.subplots(figsize=(6.8, 4.0))
    for f, color in zip(fracs, ["#1F4E79", "#C65911", "#548235"]):
        r = bass_path(p_base, contact * f)
        ax.plot(r["t"], [100 * s for s in r["share"]], color=color, label=f"AdoptionFraction = {f}")
    ax.axhline(50, color="#888888", ls="--", lw=0.8)
    ax.set_xlim(0, 15)
    ax.set_xlabel("годы")
    ax.set_ylabel("доля рынка, %")
    ax.set_title("Задача 1. S-кривая Басса")
    ax.legend(fontsize=8)
    plot = save_fig(fig, "task01_bass.png")

    # торнадо: время до 50% (если не достигнуто за 25 лет — 25)
    def t50_of(p, q_):
        t = bass_path(p, q_)["t50"]
        return 25.0 if t is None else t

    b = t50_of(p_base, q)
    lows, highs = [], []
    for factor_p, factor_q in ((0.8, 1), (1.2, 1), (1, 0.8), (1, 1.2)):
        pass
    params = [("AdEffectiveness", p_base, q), ("имитация q", p_base, q)]
    # пересчёт отдельно
    low = [t50_of(p_base * 0.8, q), t50_of(p_base, q * 0.8)]
    high = [t50_of(p_base * 1.2, q), t50_of(p_base, q * 1.2)]
    torn = tornado("task01_tornado.png", "годы до 50% рынка", ["AdEffectiveness", "q = Contact·Fraction"], low, high, b)
    draw_sd(
        "task01_sd.png",
        ["Потенциальные\nпокупатели", "Купившие"],
        ["AdoptionRate"],
        "Задача 1. Накопители и поток",
    )
    return {
        "N": 100000,
        "contact_rate": contact,
        "adoption_fraction": frac,
        "q": q,
        "p": p_base,
        "t50_base": base["t50"],
        "share_year5": _at(base, 5),
        "share_year10": _at(base, 10),
        "sensitivity": sens,
        "min_p_for_5_years": p_star,
        "budget_curve": budget_curve,
        "tornado_base_t50": b,
        "tornado_low": low,
        "tornado_high": high,
        "plot": plot,
        "tornado": torn,
    }


def _at(result, year):
    t = np.array(result["t"])
    s = np.array(result["share"])
    return float(np.interp(year, t, s))


# ---------------------------------------------------------------------------
# 2. Beer game
# ---------------------------------------------------------------------------

def beer(adj, demand_fn, weeks=80, target=60, ship_delay=2, order_delay=1):
    names = ["розница", "опт", "дистрибьютор", "завод"]
    inv = np.full(4, float(target))
    backlog = np.zeros(4)
    # трубы поставок: у каждого узла очередь длины ship_delay, заполнена стационарным спросом 15
    pipes = [np.full(ship_delay, 15.0) for _ in range(4)]
    # заказы в пути к верхнему звену
    order_pipes = [np.full(order_delay, 15.0) for _ in range(4)]
    hist_inv = []
    hist_ord = []
    orders_placed = np.full(4, 15.0)
    for w in range(weeks):
        demand = np.zeros(4)
        demand[0] = demand_fn(w)
        for i in range(1, 4):
            demand[i] = order_pipes[i - 1][0]
        received = np.zeros(4)
        for i in range(4):
            received[i] = pipes[i][0]
            inv[i] += received[i]
        shipped = np.zeros(4)
        for i in range(4):
            need = demand[i] + backlog[i]
            shipped[i] = min(max(inv[i], 0.0), need)
            inv[i] -= shipped[i]
            backlog[i] = need - shipped[i]
        # новые заказы
        new_orders = np.zeros(4)
        for i in range(4):
            new_orders[i] = max(0.0, (target - inv[i]) / adj + demand[i])
        # сдвиг труб
        for i in range(4):
            pipes[i] = np.roll(pipes[i], -1)
            pipes[i][-1] = 0.0
            order_pipes[i] = np.roll(order_pipes[i], -1)
            order_pipes[i][-1] = 0.0
        # отгрузка уходит в трубу получателя: завод производит в свою трубу, остальные — в трубу нижнего звена
        # розница получает от опта: pipes[0] пополняется отгрузкой опта
        # опт pipes[1] <- дистрибьютор, дистрибьютор pipes[2] <- завод, завод pipes[3] <- его производство (заказ завода)
        pipes[0][-1] = shipped[1]
        pipes[1][-1] = shipped[2]
        pipes[2][-1] = shipped[3]
        pipes[3][-1] = new_orders[3]  # производство без ограничения сырья, задержка ship_delay
        for i in range(3):
            order_pipes[i][-1] = new_orders[i]
        orders_placed = new_orders
        hist_inv.append(inv.copy())
        hist_ord.append(new_orders.copy())
    inv_h = np.array(hist_inv)
    ord_h = np.array(hist_ord)
    # после скачка (неделя 20)
    sl = slice(20, None)
    stats = []
    for i, name in enumerate(names):
        stats.append({
            "name": name,
            "min_inv": float(inv_h[sl, i].min()),
            "max_inv": float(inv_h[sl, i].max()),
            "std_orders": float(ord_h[sl, i].std()),
        })
    return {"inv": inv_h, "orders": ord_h, "stats": stats, "names": names}


def task2():
    def step_demand(w):
        return 15.0 if w < 20 else 20.0

    rng = np.random.default_rng(42)

    def noisy(w):
        base = 15.0 if w < 20 else 20.0
        return float(base + rng.uniform(-5, 5))

    aggressive = beer(1, step_demand)
    smooth = beer(4, step_demand)
    noisy_run = beer(1, noisy)

    fig, axes = plt.subplots(1, 2, figsize=(9.6, 4.0), sharey=True)
    weeks = np.arange(80)
    for ax, run, title in (
        (axes[0], aggressive, "AdjustmentTime = 1"),
        (axes[1], smooth, "AdjustmentTime = 4"),
    ):
        for i, name in enumerate(run["names"]):
            ax.plot(weeks, run["inv"][:, i], label=name)
        ax.axvline(20, color="#888888", ls="--", lw=0.8)
        ax.set_title(title)
        ax.set_xlabel("недели")
        ax.legend(fontsize=7)
    axes[0].set_ylabel("запас")
    plot = save_fig(fig, "task02_beer.png")

    # торнадо по амплитуде запаса завода
    def amp(adj, target, delay):
        run = beer(adj, step_demand, target=target, ship_delay=delay)
        st = run["stats"][3]
        return st["max_inv"] - st["min_inv"]

    base = amp(1, 60, 2)
    labels = ["AdjustmentTime", "TargetInventory", "ShippingDelay"]
    low = [amp(1 * 0.8, 60, 2), amp(1, 60 * 0.8, 2), amp(1, 60, 2)]  # delay целое, −20% не меняет 2
    # для задержки сравним 2 и 3 как соседние целые, а ± для времени и цели честно
    low = [amp(0.8, 60, 2), amp(1, 48, 2), amp(1, 60, 1)]
    high = [amp(1.2, 60, 2), amp(1, 72, 2), amp(1, 60, 3)]
    torn = tornado("task02_tornado.png", "размах запаса завода", labels, low, high, base)
    draw_sd(
        "task02_sd.png",
        ["Запас\nрозницы", "Запас\nопта", "Запас\nдистрибьютора", "Запас\nзавода"],
        ["отгрузка", "отгрузка", "отгрузка"],
        "Задача 2. Четыре звена цепи",
    )
    demand_std = float(np.std([20.0] * 60))
    return {
        "target": 60,
        "shock": "спрос 15 → 20 на неделе 20",
        "aggressive": aggressive["stats"],
        "smooth": smooth["stats"],
        "noisy_factory_std_orders": noisy_run["stats"][3]["std_orders"],
        "noisy_retail_std_orders": noisy_run["stats"][0]["std_orders"],
        "tornado_base": base,
        "tornado_low": low,
        "tornado_high": high,
        "plot": plot,
        "tornado": torn,
    }


# ---------------------------------------------------------------------------
# 3. SIR
# ---------------------------------------------------------------------------

def sir(contact, prob, rec_time, N=10_000_000, days=250, dt=0.1,
        lockdown_day=None, lockdown_factor=0.4, vacc_day=None, vacc_per_day=0.0, I0=500):
    S, I, R, V = N - I0, float(I0), 0.0, 0.0
    n = int(days / dt)
    ts, Ss, Is, Rs = [], [], [], []
    peak_I, peak_day = I, 0.0
    max_inc, infl_day = -1.0, None
    prev_I = I
    for k in range(n):
        t = k * dt
        c = contact
        if lockdown_day is not None and t >= lockdown_day:
            c = contact * lockdown_factor
        inf = c * prob * S * (I / N)
        rec = I / rec_time
        vac = 0.0
        if vacc_day is not None and t >= vacc_day:
            vac = min(S, vacc_per_day)
        S += (-inf - vac) * dt
        I += (inf - rec) * dt
        R += rec * dt
        V += vac * dt
        if I < 0:
            I = 0.0
        if I > peak_I:
            peak_I, peak_day = I, t
        inc = (I - prev_I) / dt
        if inc > max_inc:
            max_inc, infl_day = inc, t
        prev_I = I
        if k % 10 == 0:
            ts.append(t)
            Ss.append(S)
            Is.append(I)
            Rs.append(R)
    return {
        "t": ts, "S": Ss, "I": Is, "R": Rs,
        "peak_I": float(peak_I), "peak_day": float(peak_day),
        "inflection_day": None if infl_day is None else float(infl_day),
        "final_attack": float((N - S - V) / N),
        "R0": float(contact * prob * rec_time),
        "vaccinated_end": float(V),
    }


def task3():
    contact, prob, rec = 8.0, 0.03, 10.0  # R0 = 2.4
    base = sir(contact, prob, rec)
    lock = sir(contact, prob, rec, lockdown_day=45, lockdown_factor=0.4)
    vacc = sir(contact, prob, rec, vacc_day=30, vacc_per_day=120_000)
    fig, ax = plt.subplots(figsize=(6.8, 4.0))
    ax.plot(base["t"], np.array(base["I"]) / 1e6, label="без мер", color="#C65911")
    ax.plot(lock["t"], np.array(lock["I"]) / 1e6, label="локдаун с 30-го дня", color="#1F4E79")
    ax.plot(vacc["t"], np.array(vacc["I"]) / 1e6, label="локдаун и вакцинация", color="#548235")
    ax.set_xlabel("дни")
    ax.set_ylabel("заражённые, млн")
    ax.set_title("Задача 3. Модель SIR")
    ax.legend(fontsize=8)
    plot = save_fig(fig, "task03_sir.png")

    fig, ax = plt.subplots(figsize=(5.6, 4.2))
    ax.plot(np.array(base["S"]) / 1e6, np.array(base["I"]) / 1e6, color="#1F4E79")
    ax.set_xlabel("восприимчивые, млн")
    ax.set_ylabel("заражённые, млн")
    ax.set_title("Фазовый портрет без мер")
    phase = save_fig(fig, "task03_phase.png")

    def peak(c, p, rt):
        return sir(c, p, rt)["peak_I"] / 1e6

    b = peak(contact, prob, rec)
    low = [peak(contact * 0.8, prob, rec), peak(contact, prob * 0.8, rec), peak(contact, prob, rec * 0.8)]
    high = [peak(contact * 1.2, prob, rec), peak(contact, prob * 1.2, rec), peak(contact, prob, rec * 1.2)]
    torn = tornado(
        "task03_tornado.png", "пик заражённых, млн",
        ["ContactRate", "InfectionProbability", "RecoveryTime"], low, high, b,
    )
    draw_sd(
        "task03_sd.png",
        ["Восприимчивые", "Заражённые", "Выздоровевшие"],
        ["InfectionRate", "RecoveryRate"],
        "Задача 3. SIR",
    )
    return {
        "N": 10_000_000, "I0": 500,
        "contact": contact, "prob": prob, "recovery_days": rec,
        "base": _sir_brief(base), "lock": _sir_brief(lock), "vacc": _sir_brief(vacc),
        "plot": plot, "phase": phase, "tornado": torn,
        "tornado_base": b, "tornado_low": low, "tornado_high": high,
    }


def _sir_brief(r):
    return {
        "R0": r["R0"],
        "peak_I": r["peak_I"],
        "peak_day": r["peak_day"],
        "inflection_day": r["inflection_day"],
        "final_attack": r["final_attack"],
    }


# ---------------------------------------------------------------------------
# 4. Рыба
# ---------------------------------------------------------------------------

def fish(quota, years=40, dt=0.05, F0=10_000, K=20_000, birth=0.80, death=0.25, tau=2.0):
    delay_n = int(round(tau / dt))
    hist = [F0] * (delay_n + 1)
    F = float(F0)
    ts, Fs, catch = [], [], []
    for i in range(int(years / dt)):
        Fd = hist[-delay_n]
        births = birth * Fd * (1 - Fd / K)
        deaths = death * F
        fishing = min(max(quota, 0.0), max(F, 0.0) / dt)  # не выловить больше наличного за шаг
        # quota — тонн в год, за шаг quota*dt, но не больше F
        fishing_step = min(quota * dt, max(F, 0.0))
        F = F + (births - deaths) * dt - fishing_step
        if F < 0:
            F = 0.0
        hist.append(F)
        if i % 4 == 0:
            ts.append((i + 1) * dt)
            Fs.append(F)
            catch.append(fishing_step / dt)
    return {"t": ts, "F": Fs, "final": float(F), "mean_catch_last5": float(np.mean(catch[-int(5 / (4 * dt)):]))}


def task4():
    quotas = [0, 1000, 1500, 1800, 2200, 2500, 4000]
    rows = []
    for h in quotas:
        r = fish(h)
        rows.append({"quota": h, "final": r["final"], "catch": r["mean_catch_last5"]})
    critical = None
    for h in np.linspace(1500, 4000, 51):
        if fish(float(h))["final"] < 1000:
            critical = float(h)
            break
    scan = []
    for h in np.linspace(0, critical - 50 if critical else 2000, 40):
        r = fish(float(h))
        if r["final"] > 5000:
            scan.append({"quota": float(h), "final": r["final"], "catch": r["mean_catch_last5"]})
    best = max(scan, key=lambda r: r["catch"]) if scan else rows[0]

    fig, ax = plt.subplots(figsize=(6.8, 4.0))
    for h, color in ((0, "#548235"), (2500, "#1F4E79"), (4000, "#C65911"), (5000, "#833C0C")):
        r = fish(h)
        ax.plot(r["t"], r["F"], color=color, label=f"квота {h}")
    ax.set_xlabel("годы")
    ax.set_ylabel("популяция, т")
    ax.set_title("Задача 4. Популяция при разной квоте")
    ax.legend(fontsize=8)
    plot = save_fig(fig, "task04_fish.png")

    fig, ax = plt.subplots(figsize=(6.4, 3.8))
    hs = np.linspace(0, 5500, 23)
    finals = [fish(float(h))["final"] for h in hs]
    catches = [fish(float(h))["mean_catch_last5"] for h in hs]
    ax.plot(hs, catches, color="#1F4E79", label="средний вылов за последние 5 лет")
    ax.set_xlabel("квота, т/год")
    ax.set_ylabel("вылов, т/год")
    ax.set_title("Диаграмма устойчивого вылова")
    plot2 = save_fig(fig, "task04_yield.png")

    def fin(b, d, K):
        return fish(1500, birth=b, death=d, K=K)["final"]

    b0 = fin(0.80, 0.25, 20000)
    low = [fin(0.64, 0.25, 20000), fin(0.80, 0.20, 20000), fin(0.80, 0.25, 16000)]
    high = [fin(0.96, 0.25, 20000), fin(0.80, 0.30, 20000), fin(0.80, 0.25, 24000)]
    torn = tornado("task04_tornado.png", "популяция через 40 лет при квоте 3000", ["BirthFraction", "смертность", "ёмкость K"], low, high, b0)
    draw_sd(
        "task04_sd.png",
        ["Популяция"],
        [],
        "Задача 4. Один накопитель: рождаемость, смертность, вылов",
    )
    return {
        "F0": 10000, "K": 20000, "birth": 0.8, "death": 0.25, "tau": 2,
        "rows": rows, "critical_quota": critical, "best": best,
        "plot": plot, "yield_plot": plot2, "tornado": torn,
        "tornado_base": b0, "tornado_low": low, "tornado_high": high,
    }


# ---------------------------------------------------------------------------
# 5. Электроэнергия
# ---------------------------------------------------------------------------

def power_day(capacity_mwh, elasticity=0.12, price0=3.0, threshold=1400.0, k_exp=0.0028):
    hours = np.arange(24)
    # базовый профиль, МВт
    base = 1100 + 180 * np.sin((hours - 8) / 24 * 2 * np.pi) + 650 * np.exp(-0.5 * ((hours - 19) / 1.8) ** 2)
    base = np.clip(base, 800, None)
    # мощность подобрана так, чтобы заряд и разряд укладывались в ночные и пиковые часы
    charge_max = capacity_mwh / 3.0 if capacity_mwh else 0.0
    soc = 0.15 * capacity_mwh
    net = np.zeros(24)
    price = np.zeros(24)
    soc_hist = np.zeros(24)
    for h in range(24):
        # цена от базовой нагрузки, батарея реагирует, затем цена пересчитывается
        p_pre = price0 * np.exp(k_exp * max(0.0, base[h] - threshold))
        flow = 0.0  # плюс — заряд из сети
        if capacity_mwh > 0:
            if h <= 6 and soc < capacity_mwh:
                flow = min(charge_max, capacity_mwh - soc)
            elif h in (18, 19, 20) and soc > 0:
                flow = -min(charge_max, soc)
        soc = min(capacity_mwh, max(0.0, soc + flow))
        load = base[h] + flow
        p = price0 * np.exp(k_exp * max(0.0, load - threshold))
        # эластичность спроса
        demand = base[h] * (price0 / p) ** elasticity
        load = demand + flow
        p = price0 * np.exp(k_exp * max(0.0, load - threshold))
        net[h] = load
        price[h] = p
        soc_hist[h] = soc
    return {"hour": hours, "base": base, "net": net, "price": price,
            "peak": float(net.max()), "peak_base": float(base.max()),
            "mean_price": float(price.mean()), "peak_price": float(price.max())}


def task5():
    caps = [0, 400, 1200, 2500]
    rows = [dict(capacity=c, **{k: power_day(c)[k] for k in ("peak", "mean_price", "peak_price")}) for c in caps]
    fig, ax = plt.subplots(figsize=(6.8, 4.0))
    for c, color in ((0, "#C65911"), (1200, "#1F4E79"), (2500, "#548235")):
        r = power_day(c)
        ax.plot(r["hour"], r["net"], color=color, label=f"батареи {c} МВт·ч")
    ax.set_xlabel("час")
    ax.set_ylabel("нагрузка на сеть, МВт")
    ax.set_title("Задача 5. Суточный профиль нагрузки")
    ax.legend(fontsize=8)
    plot = save_fig(fig, "task05_power.png")

    def peak(cap, elas, thr):
        return power_day(cap, elasticity=elas, threshold=thr)["peak"]

    b = peak(1200, 0.12, 1400)
    low = [peak(960, 0.12, 1400), peak(1200, 0.096, 1400), peak(1200, 0.12, 1120)]
    high = [peak(1440, 0.12, 1400), peak(1200, 0.144, 1400), peak(1200, 0.12, 1680)]
    torn = tornado("task05_tornado.png", "пиковая нагрузка, МВт", ["ёмкость батарей", "эластичность", "порог цены"], low, high, b)
    draw_sd(
        "task05_sd.png",
        ["Заряд батарей"],
        [],
        "Задача 5. Накопитель заряда; нагрузка сети — вспомогательная переменная",
    )
    return {"rows": rows, "plot": plot, "tornado": torn, "tornado_base": b, "tornado_low": low, "tornado_high": high,
            "peak_cut_2500": rows[0]["peak"] - rows[-1]["peak"]}


# ---------------------------------------------------------------------------
# 6. Транспорт
# ---------------------------------------------------------------------------

def transport(years=12, metro_boost_year=5, road_factor=1.0, N=1_000_000,
              road_cap=400_000, metro_cap0=350_000, metro_cap1=550_000, adapt=0.6):
    car = 700_000.0
    metro = N - car
    dt = 0.02
    ts, cars, mts, tcar, tmetro = [], [], [], [], []
    for i in range(int(years / dt)):
        t = i * dt
        cap_m = metro_cap0 if t < metro_boost_year else metro_cap1
        cap_r = road_cap * road_factor
        car_time = 20 * (1 + 0.15 * (car / cap_r) ** 4)
        if metro <= cap_m:
            metro_time = 42.0
        else:
            metro_time = 42 * (metro / cap_m) ** 2
        sat_c = 1.0 / car_time
        sat_m = 1.0 / metro_time
        switch = (car * sat_m - metro * sat_c) / adapt  # в год, из авто в метро
        car -= switch * dt
        metro += switch * dt
        # держим сумму
        car = min(max(car, 0.0), N)
        metro = N - car
        if i % 5 == 0:
            ts.append(t)
            cars.append(car)
            mts.append(metro)
            tcar.append(car_time)
            tmetro.append(metro_time)
    return {"t": ts, "car": cars, "metro": mts, "tcar": tcar, "tmetro": tmetro,
            "car_end": float(car), "metro_end": float(metro),
            "tcar_end": float(car_time), "tmetro_end": float(metro_time)}


def braess(n=4000):
    # без моста: два маршрута, равновесие пополам
    # время = x/100 + 45
    x = n / 2
    t_without = x / 100 + 45
    # с мостом нулевой стоимости все едут по двум линейным звеньям
    t_with = n / 100 + n / 100
    return {"drivers": n, "time_without": t_without, "time_with": t_with}


def task6():
    base = transport()
    more_roads = transport(road_factor=1.4)
    no_metro = transport(metro_cap1=350_000)
    br = braess()
    fig, ax = plt.subplots(figsize=(6.8, 4.0))
    ax.plot(base["t"], np.array(base["car"]) / 1e3, color="#C65911", label="авто, базовая")
    ax.plot(base["t"], np.array(base["metro"]) / 1e3, color="#1F4E79", label="метро, базовая")
    ax.plot(more_roads["t"], np.array(more_roads["car"]) / 1e3, color="#C65911", ls="--", label="авто, дороги +40%")
    ax.axvline(5, color="#888888", ls=":", lw=0.9)
    ax.set_xlabel("годы")
    ax.set_ylabel("тысяч человек")
    ax.set_title("Задача 6. Выбор способа поездки")
    ax.legend(fontsize=8)
    plot = save_fig(fig, "task06_city.png")

    def tend(road, capm):
        return transport(road_factor=road, metro_cap1=capm)["tcar_end"]

    b = tend(1.0, 550_000)
    low = [tend(0.8, 550_000), tend(1.0, 550_000 * 0.8), tend(1.0, 550_000)]
    # adapt отдельно
    def tend_adapt(a):
        return transport(adapt=a)["tcar_end"]
    low = [tend(0.8, 550_000), tend(1.0, 440_000), tend_adapt(0.48)]
    high = [tend(1.2, 550_000), tend(1.0, 660_000), tend_adapt(0.72)]
    torn = tornado("task06_tornado.png", "время на авто в конце, мин", ["ёмкость дорог", "ёмкость метро", "AdaptationTime"], low, high, b)
    draw_sd(
        "task06_sd.png",
        ["Ездят\nна авто", "Ездят\nна метро"],
        ["переключение"],
        "Задача 6. Два накопителя поездок",
    )
    return {
        "base_car_before": float(np.interp(4.9, base["t"], base["car"])),
        "base_car_end": base["car_end"],
        "base_tcar_end": base["tcar_end"],
        "roads_car_end": more_roads["car_end"],
        "roads_tcar_end": more_roads["tcar_end"],
        "no_metro_tcar_end": no_metro["tcar_end"],
        "braess": br,
        "plot": plot, "tornado": torn,
        "tornado_base": b, "tornado_low": low, "tornado_high": high,
    }


# ---------------------------------------------------------------------------
# 7. Дебиторка
# ---------------------------------------------------------------------------

def receivables(delay_after=45, factor_day=None, days=360, sales=100.0, expense=90.0, cash0=800.0):
    delay0 = 45
    # очередь продаж
    queue = [sales] * delay0
    ar = sales * delay0
    cash = cash0
    overdue = 0.0
    hist_c, hist_ar, hist_od = [], [], []
    min_cash = cash
    min_day = 0
    for d in range(days):
        delay = delay0 if d < 120 else delay_after
        queue.append(sales)
        # нормальное поступление — то, что созрело по первоначальной задержке
        collected = 0.0
        if delay == delay0:
            collected = queue.pop(0)
        else:
            # кризис: платежи не выходят, пока очередь короче новой задержки
            if len(queue) > delay:
                collected = queue.pop(0)
            # иначе продажи копятся
        if factor_day is not None and d == factor_day:
            nominal = sum(queue)
            cash += 0.9 * nominal
            queue = []
            collected = 0.0
        if factor_day is not None and d > factor_day:
            # новые продажи банк оплачивает сразу, удерживая 10%
            collected = 0.9 * sales
            queue = []
        ar = sum(queue)
        extra = max(0, len(queue) - delay0) * sales if delay > delay0 else 0.0
        overdue = extra
        cash += collected - expense
        if cash < min_cash:
            min_cash, min_day = cash, d
        if d % 2 == 0:
            hist_c.append(cash)
            hist_ar.append(ar)
            hist_od.append(overdue)
    return {
        "cash": hist_c, "ar": hist_ar,
        "min_cash": float(min_cash), "min_day": int(min_day),
        "end_cash": float(cash), "end_ar": float(ar), "end_overdue": float(overdue),
    }


def task7():
    steady = receivables(45)
    crisis = receivables(90)
    factor = receivables(90, factor_day=120)
    fig, ax = plt.subplots(figsize=(6.8, 4.0))
    days = np.arange(len(crisis["cash"])) * 2
    ax.plot(days, steady["cash"], label="отсрочка 45 дней", color="#548235")
    ax.plot(days, crisis["cash"], label="с 120-го дня отсрочка 90", color="#C65911")
    ax.plot(days, factor["cash"], label="кризис и факторинг", color="#1F4E79")
    ax.axhline(0, color="#888888", lw=0.8)
    ax.set_xlabel("дни")
    ax.set_ylabel("касса")
    ax.set_title("Задача 7. Денежный остаток")
    ax.legend(fontsize=8)
    plot = save_fig(fig, "task07_cash.png")

    def gap(sales, expense):
        return receivables(90, sales=sales, expense=expense)["min_cash"]

    b = gap(100, 90)
    low = [gap(80, 90), gap(100, 72), receivables(72)["min_cash"]]
    high = [gap(120, 90), gap(100, 108), receivables(108)["min_cash"]]
    torn = tornado("task07_tornado.png", "минимум кассы при кризисе", ["продажи", "расходы", "новая отсрочка"], low, high, b)
    draw_sd(
        "task07_sd.png",
        ["Дебиторка", "Касса"],
        ["поступления"],
        "Задача 7. Дебиторка и касса",
    )
    return {
        "steady": {k: steady[k] for k in ("min_cash", "end_cash", "end_ar")},
        "crisis": {k: crisis[k] for k in ("min_cash", "min_day", "end_cash", "end_ar", "end_overdue")},
        "factor": {k: factor[k] for k in ("min_cash", "min_day", "end_cash", "end_ar")},
        "plot": plot, "tornado": torn,
        "tornado_base": b, "tornado_low": low, "tornado_high": high,
    }


# ---------------------------------------------------------------------------
# 8. Озеро
# ---------------------------------------------------------------------------

def lake(loading, years=50, dt=0.02, release_on=True, P0=0.4, A0=1.0, O0=9.5):
    P, A, O = float(P0), float(A0), float(O0)
    ts, Ps, As, Os = [], [], [], []
    for i in range(int(years / dt)):
        growth = 2.0 * (P / (P + 3.0)) * A * (1 - A / 80.0)
        death = 0.6 * A
        dA = growth - death
        dO = 1.0 * (10.0 - O) - 0.15 * A
        release = (7.5 / (1.0 + np.exp(1.8 * (O - 5.5)))) if release_on else 0.0
        dP = loading - 0.8 * P + release
        A = max(0.0, A + dA * dt)
        O = min(12.0, max(0.0, O + dO * dt))
        P = max(0.0, P + dP * dt)
        if i % 10 == 0:
            ts.append(i * dt)
            Ps.append(P)
            As.append(A)
            Os.append(O)
    clear = O > 6 and A < 25
    return {"t": ts, "P": Ps, "A": As, "O": Os, "final_A": float(A), "final_O": float(O), "final_P": float(P), "clear": bool(clear)}


def task8():
    loads = [0.4, 0.8, 1.2, 1.35, 1.6, 2.0]
    rows = []
    for L in loads:
        r = lake(L)
        rows.append({"L": L, "A": r["final_A"], "O": r["final_O"], "P": r["final_P"], "clear": r["clear"]})
    # гистерезис: 25 лет высокого L, затем 25 лет низкого
    def hysteresis(high, low):
        r1 = lake(high, years=60)
        r2 = lake(low, years=60, P0=r1["final_P"], A0=r1["final_A"], O0=r1["final_O"])
        return {"after_high_A": r1["final_A"], "after_high_O": r1["final_O"],
                "after_return_A": r2["final_A"], "after_return_O": r2["final_O"], "clear": r2["clear"]}

    hyst = hysteresis(1.6, 0.4)
    safe = hysteresis(0.8, 0.4)
    fig, ax = plt.subplots(figsize=(6.8, 4.0))
    for L, color in ((0.8, "#548235"), (1.2, "#C65911"), (1.6, "#833C0C")):
        r = lake(L, years=25)
        ax.plot(r["t"], r["O"], color=color, label=f"нагрузка {L}")
    ax.axhline(4.2, color="#888888", ls="--", lw=0.8, label="порог кислорода")
    ax.set_xlabel("годы")
    ax.set_ylabel("кислород")
    ax.set_title("Задача 8. Кислород в озере")
    ax.legend(fontsize=8)
    plot = save_fig(fig, "task08_lake.png")

    def algae(L, gmul=1.0):
        # варьируем нагрузку; gmul не вшит — сравниваем нагрузку, порог и начальный фосфор через отдельные прогоны
        return lake(L)["final_A"]

    b = lake(1.2)["final_O"]
    low = [lake(0.96)["final_O"], lake(1.2, P0=0.32)["final_O"], lake(1.2, A0=0.8)["final_O"]]
    high = [lake(1.44)["final_O"], lake(1.2, P0=0.48)["final_O"], lake(1.2, A0=1.2)["final_O"]]
    torn = tornado("task08_tornado.png", "кислород в конце расчёта", ["нагрузка фосфором", "стартовый фосфор", "стартовые водоросли"], low, high, b)
    draw_sd(
        "task08_sd.png",
        ["Фосфор", "Водоросли", "Кислород"],
        ["поглощение", "дыхание"],
        "Задача 8. Три накопителя озера",
    )
    # критическая нагрузка
    critical = None
    for L in np.linspace(0.8, 2.2, 57):
        if not lake(float(L))["clear"]:
            critical = float(L)
            break
    return {"rows": rows, "critical_loading": critical, "hysteresis_high": hyst, "hysteresis_safe": safe,
            "plot": plot, "tornado": torn, "tornado_base": b, "tornado_low": low, "tornado_high": high}


# ---------------------------------------------------------------------------
# 9. Персонал
# ---------------------------------------------------------------------------

def staff(hire, years=8, dt=0.05, required=70.0, prod=1.0, burn_coef=0.28):
    J, M, S, B = 50.0, 12.0, 14.0, 0.0
    ts, Ss, Bs, Ws = [], [], [], []
    burned_cum = 0.0
    for i in range(int(years / dt)):
        workload = min(3.0, required / max(S * prod, 8.0))
        promo_jm = J / 1.0
        promo_ms = M / 1.5
        att_j, att_m, att_s = 0.12 * J, 0.08 * M, 0.05 * S
        burnout = burn_coef * max(workload - 1.0, 0.0) * S
        J += (hire + -promo_jm - att_j) * dt
        M += (promo_jm - promo_ms - att_m) * dt
        S += (promo_ms - att_s - burnout) * dt
        B += (burnout - 0.5 * B) * dt
        J, M, S, B = [max(0.0, x) for x in (J, M, S, B)]
        burned_cum += burnout * dt
        if i % 4 == 0:
            ts.append(i * dt)
            Ss.append(S)
            Bs.append(burned_cum)
            Ws.append(workload)
    # состояние на 3-м году
    k3 = int(np.argmin(np.abs(np.array(ts) - 3.0)))
    return {"t": ts, "S": Ss, "burned": Bs, "W": Ws,
            "S3": float(Ss[k3]), "W3": float(Ws[k3]), "burn3": float(Bs[k3]),
            "Send": float(S), "Wend": float(workload), "burn_end": float(burned_cum)}


def task9():
    hires = [10, 25, 40, 55]
    rows = []
    for h in hires:
        r = staff(h)
        rows.append({"hire": h, "S3": r["S3"], "W3": r["W3"], "burn3": r["burn3"], "Send": r["Send"], "Wend": r["Wend"]})
    # минимальный найм, при котором на 3-м году нагрузка <= 1.15 и выгорание за 3 года < 40
    best = None
    for h in np.linspace(10, 90, 81):
        r = staff(float(h))
        if r["W3"] <= 1.15 and r["S3"] >= 60 and r["burn3"] <= 30:
            best = {"hire": float(h), "S3": r["S3"], "W3": r["W3"], "burn3": r["burn3"]}
            break
    fig, ax = plt.subplots(figsize=(6.8, 4.0))
    for h, color in ((10, "#C65911"), (25, "#1F4E79"), (55, "#548235")):
        r = staff(h)
        ax.plot(r["t"], r["S"], color=color, label=f"найм {h} джунов/год")
    ax.axhline(70, color="#888888", ls="--", lw=0.8, label="нужная численность сеньоров")
    ax.set_xlabel("годы")
    ax.set_ylabel("сеньоры")
    ax.set_title("Задача 9. Численность сеньоров")
    ax.legend(fontsize=8)
    plot = save_fig(fig, "task09_staff.png")

    def w3(h, coef):
        return staff(h, burn_coef=coef)["W3"]

    b = w3(40, 0.28)
    low = [w3(32, 0.28), w3(40, 0.224), staff(40, required=56)["W3"]]
    high = [w3(48, 0.28), w3(40, 0.336), staff(40, required=84)["W3"]]
    torn = tornado("task09_tornado.png", "нагрузка на 3-м году", ["найм", "коэффициент выгорания", "объём работ"], low, high, b)
    draw_sd(
        "task09_sd.png",
        ["Junior", "Middle", "Senior", "Выгоревшие"],
        ["повышение", "повышение", "выгорание"],
        "Задача 9. Карьерная цепочка",
    )
    return {"required": 70, "rows": rows, "best": best, "plot": plot, "tornado": torn,
            "tornado_base": b, "tornado_low": low, "tornado_high": high}


# ---------------------------------------------------------------------------
# 10. IS-LM
# ---------------------------------------------------------------------------

def islm(shock=0.05, lam=0.05, quarters=12, k=0.5, h=2.0, b=10.0, c=0.8, M0=40.0, Y0=100.0):
    A = (1 - c) * Y0 + b * ((k * Y0 - M0) / h)  # автономные расходы под начальное равновесие
    Y = Y0
    M = M0
    ts, Ys, iss = [], [], []
    for q in range(quarters):
        if q == 1:
            M = M0 * (1 + shock)
        i = (k * Y - M) / h
        Y_des = (A - b * i) / (1 - c)
        Y = Y + lam * (Y_des - Y)
        i = (k * Y - M) / h
        ts.append(q)
        Ys.append(Y)
        iss.append(i)
    # новое статическое равновесие
    #  (1-c) Y + b i = A, i = (k Y - M)/h
    M1 = M0 * (1 + shock)
    # (1-c) Y + b/h (k Y - M) = A
    coef = (1 - c) + b * k / h
    Y_eq = (A + b * M1 / h) / coef
    i_eq = (k * Y_eq - M1) / h
    return {"t": ts, "Y": Ys, "i": iss, "Y8": float(Ys[8]), "i8": float(iss[8]),
            "Y_eq": float(Y_eq), "i_eq": float(i_eq), "Y0": Y0, "M0": M0, "M1": M1, "A": float(A)}


def task10():
    base = islm(0.05)
    no = islm(0.0)
    big = islm(0.10)
    fig, ax = plt.subplots(figsize=(6.8, 4.0))
    ax.plot(base["t"], base["Y"], color="#1F4E79", label="денежная масса +5%")
    ax.plot(big["t"], big["Y"], color="#548235", label="денежная масса +10%")
    ax.plot(no["t"], no["Y"], color="#888888", ls="--", label="без импульса")
    ax.axvline(8, color="#C65911", ls=":", lw=0.9)
    ax.set_xlabel("кварталы")
    ax.set_ylabel("ВВП, индекс")
    ax.set_title("Задача 10. Отклик ВВП на денежный импульс")
    ax.legend(fontsize=8)
    plot = save_fig(fig, "task10_islm.png")

    def y8(shock, lam, bsen):
        return islm(shock, lam=lam, b=bsen)["Y8"]

    bse = y8(0.05, 0.05, 10)
    low = [y8(0.04, 0.05, 10), y8(0.05, 0.04, 10), y8(0.05, 0.05, 8)]
    high = [y8(0.06, 0.05, 10), y8(0.05, 0.06, 10), y8(0.05, 0.05, 12)]
    torn = tornado("task10_tornado.png", "ВВП на 8-м квартале", ["размер импульса", "скорость подстройки λ", "чувствительность инвестиций b"], low, high, bse)
    draw_sd(
        "task10_sd.png",
        ["ВВП", "Денежная\nмасса"],
        ["подстройка"],
        "Задача 10. ВВП подстраивается, ставка считается алгебраически",
    )
    return {"base": {k: base[k] for k in ("Y0", "Y8", "i8", "Y_eq", "i_eq", "M0", "M1", "A")},
            "plus10_Y8": big["Y8"], "plot": plot, "tornado": torn,
            "tornado_base": bse, "tornado_low": low, "tornado_high": high,
            "lambda": 0.05}


def main():
    results = {
        "t1": task1(),
        "t2": task2(),
        "t3": task3(),
        "t4": task4(),
        "t5": task5(),
        "t6": task6(),
        "t7": task7(),
        "t8": task8(),
        "t9": task9(),
        "t10": task10(),
    }

    def conv(o):
        if isinstance(o, (np.floating,)):
            return float(o)
        if isinstance(o, (np.integer,)):
            return int(o)
        if isinstance(o, np.ndarray):
            return o.tolist()
        raise TypeError(type(o))

    path = os.path.join(OUT, "results.json")
    with open(path, "w", encoding="utf-8") as f:
        json.dump(results, f, ensure_ascii=False, indent=2, default=conv)
    print(path)


if __name__ == "__main__":
    main()

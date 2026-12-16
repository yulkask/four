// Семинар 10. Задача Дирихле для уравнения Пуассона, метод Гаусса–Зейделя, MPI.
//
//   u_xx + u_yy = f(x, y) = 1,   0 < x,y < 1,   u = 0 на границе.
//
// Сетка с шагом h = 1/(N+1): внутренние узлы i,j = 1..N, на границе нули.
// Пятиточечная схема:
//   u[i,j] = (u[i-1,j] + u[i+1,j] + u[i,j-1] + u[i,j+1] - h²) / 4
// Новое значение сразу пишется в сетку. Останов: max|u_new - u_old| < eps.
//
// Параллельная схема — ленточное разбиение по строкам (материал hpcc.unn.ru).
// У процесса свои строки и по одной строке-ореолу сверху и снизу.
// Перед проходом процессы обмениваются крайними строками: сосед сверху
// для первой строки полосы — это значение с прошлого шага другого процесса.
// Внутри полосы порядок прежний: сосед слева и сосед сверху уже новые.
#include <mpi.h>

#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>

struct Run {
    double seconds;
    int iters;
    double dmax;
    double umin;
};

// Какому процессу достаётся какой кусок строк 1..N.
// Если N не делится на число процессов, первые (N % p) процессов
// получают на одну строку больше. Пустых процессов нет при N >= p.
struct Strip {
    int start; // глобальный номер первой своей строки, нумерация с 1
    int count;
};

static Strip strip_for(int rank, int size, int N) {
    int base = N / size;
    int extra = N % size;
    Strip s;
    s.count = base + (rank < extra ? 1 : 0);
    if (rank < extra)
        s.start = 1 + rank * (base + 1);
    else
        s.start = 1 + extra * (base + 1) + (rank - extra) * base;
    return s;
}

static double grid_min(const double* u, int N) {
    int M = N + 2;
    double m = 0.0;
    for (int i = 1; i <= N; i++)
        for (int j = 1; j <= N; j++) {
            double v = u[(size_t)i * M + j];
            if (v < m) m = v;
        }
    return m;
}

static double max_diff(const double* a, const double* b, int N) {
    int M = N + 2;
    double m = 0.0;
    for (int i = 1; i <= N; i++)
        for (int j = 1; j <= N; j++) {
            double d = fabs(a[(size_t)i * M + j] - b[(size_t)i * M + j]);
            if (d > m) m = d;
        }
    return m;
}

// Последовательный обход по строкам. Сосед слева и сосед сверху уже новые.
// Та же схема, что в семинаре 9: от неё считается ускорение.
static Run gauss_seidel_serial(double* u, int N, double h2, double eps, int max_iters) {
    int M = N + 2;
    double t0 = MPI_Wtime();
    int it = 0;
    double dmax = 0.0;
    do {
        dmax = 0.0;
        for (int i = 1; i <= N; i++) {
            double* row = u + (size_t)i * M;
            const double* up = u + (size_t)(i - 1) * M;
            const double* dn = u + (size_t)(i + 1) * M;
            for (int j = 1; j <= N; j++) {
                double old = row[j];
                double neu = 0.25 * (up[j] + dn[j] + row[j - 1] + row[j + 1] - h2);
                row[j] = neu;
                double d = fabs(neu - old);
                if (d > dmax) dmax = d;
            }
        }
        it++;
    } while (dmax > eps && it < max_iters);
    Run r;
    r.seconds = MPI_Wtime() - t0;
    r.iters = it;
    r.dmax = dmax;
    r.umin = grid_min(u, N);
    return r;
}

// Обмен крайними строками полосы. Верхний ореол получает последнюю строку
// предыдущего процесса, нижний — первую строку следующего.
// Край области не с кем менять: там так и остаётся граничный ноль.
// Isend/Irecv, чтобы два встречных сообщения не встали в тупик.
static void exchange(double* u, int count, int M, int rank, int size) {
    if (size == 1 || count == 0) return;
    double* top = u;                              // ореол сверху
    double* first = u + (size_t)1 * M;            // первая своя строка
    double* last = u + (size_t)count * M;         // последняя своя строка
    double* bot = u + (size_t)(count + 1) * M;    // ореол снизу
    MPI_Request req[4];
    int nreq = 0;
    if (rank > 0) {
        MPI_Irecv(top, M, MPI_DOUBLE, rank - 1, 10, MPI_COMM_WORLD, &req[nreq++]);
        MPI_Isend(first, M, MPI_DOUBLE, rank - 1, 11, MPI_COMM_WORLD, &req[nreq++]);
    }
    if (rank + 1 < size) {
        MPI_Irecv(bot, M, MPI_DOUBLE, rank + 1, 11, MPI_COMM_WORLD, &req[nreq++]);
        MPI_Isend(last, M, MPI_DOUBLE, rank + 1, 10, MPI_COMM_WORLD, &req[nreq++]);
    }
    MPI_Waitall(nreq, req, MPI_STATUSES_IGNORE);
}

// Локальная сетка: строка 0 — ореол сверху, строки 1..count — свои,
// строка count+1 — ореол снизу. Столбцы 0 и N+1 — граница, их не пишем.
static Run gauss_seidel_mpi(double* u, int N, int rank, int size, double h2, double eps, int max_iters) {
    Strip s = strip_for(rank, size, N);
    int M = N + 2;
    // Барьер, чтобы время считалось от общего старта, а не от того,
    // кто раньше закончил обнуление массива.
    MPI_Barrier(MPI_COMM_WORLD);
    double t0 = MPI_Wtime();
    int it = 0;
    double dmax = 0.0;
    do {
        exchange(u, s.count, M, rank, size);
        double local = 0.0;
        for (int i = 1; i <= s.count; i++) {
            double* row = u + (size_t)i * M;
            const double* up = u + (size_t)(i - 1) * M;
            const double* dn = u + (size_t)(i + 1) * M;
            for (int j = 1; j <= N; j++) {
                double old = row[j];
                // Внутри полосы row[j-1] и строка сверху уже новые.
                // На стыке полос строка сверху — ореол с предыдущей итерации.
                double neu = 0.25 * (up[j] + dn[j] + row[j - 1] + row[j + 1] - h2);
                row[j] = neu;
                double d = fabs(neu - old);
                if (d > local) local = d;
            }
        }
        // Порог общий: пока хотя бы в одной полосе поправка больше eps, идём дальше.
        MPI_Allreduce(&local, &dmax, 1, MPI_DOUBLE, MPI_MAX, MPI_COMM_WORLD);
        it++;
    } while (dmax > eps && it < max_iters);
    MPI_Barrier(MPI_COMM_WORLD);
    Run r;
    r.seconds = MPI_Wtime() - t0;
    r.iters = it;
    r.dmax = dmax;
    r.umin = 0.0;
    return r;
}

static double* alloc_grid(int N) {
    int M = N + 2;
    double* u = (double*)calloc((size_t)M * M, sizeof(double));
    if (!u) {
        fprintf(stderr, "Недостаточно памяти для N=%d\n", N);
        MPI_Abort(MPI_COMM_WORLD, 1);
    }
    return u;
}

static void gather_grid(double* local, double* full, int N, int rank, int size) {
    Strip s = strip_for(rank, size, N);
    int M = N + 2;
    int* counts = (int*)malloc((size_t)size * sizeof(int));
    int* displs = (int*)malloc((size_t)size * sizeof(int));
    if (!counts || !displs) MPI_Abort(MPI_COMM_WORLD, 1);
    for (int r = 0; r < size; r++) {
        Strip t = strip_for(r, size, N);
        counts[r] = t.count * M;
        // Кладём полосу на её глобальные строки. Строка 0 и строка N+1 — граница.
        displs[r] = t.start * M;
    }
    double dummy = 0.0;
    MPI_Gatherv(local + M, s.count * M, MPI_DOUBLE,
                rank == 0 ? full : &dummy, counts, displs, MPI_DOUBLE,
                0, MPI_COMM_WORLD);
    free(counts);
    free(displs);
}

// Один прогон с обнулением. Все процессы вызывают вместе.
static Run once_parallel(double* local, int N, int rank, int size, double h2, double eps, int max_iters) {
    Strip s = strip_for(rank, size, N);
    int M = N + 2;
    memset(local, 0, (size_t)(s.count + 2) * M * sizeof(double));
    return gauss_seidel_mpi(local, N, rank, size, h2, eps, max_iters);
}

int main(int argc, char** argv) {
    MPI_Init(&argc, &argv);
    int rank = 0, size = 1;
    MPI_Comm_rank(MPI_COMM_WORLD, &rank);
    MPI_Comm_size(MPI_COMM_WORLD, &size);

    const double eps = 1e-4;
    const int repeats = 5;
    int sizes[] = {10, 100, 1000, 2000, 3000};
    int n_sizes = 5;

    // Узел (1,1) на первой итерации с нулевой сетки. Соседи — граница
    // или ещё не обновлённые нули, поэтому формула сводится к -h²/4.
    // Это можно пересчитать руками: h = 1/11, u = -1/(4*121) = -1/484.
    {
        const int N = 10;
        double h2 = 1.0 / (N + 1) / (N + 1);
        double expect = -0.25 * h2;
        Strip s = strip_for(rank, size, N);
        int M = N + 2;
        double* local = (double*)calloc((size_t)(s.count + 2) * M, sizeof(double));
        if (!local) MPI_Abort(MPI_COMM_WORLD, 1);
        Run one = once_parallel(local, N, rank, size, h2, 0.0, 1);
        double got = 0.0;
        if (rank == 0) got = local[(size_t)1 * M + 1];
        if (rank == 0) {
            double* seq = alloc_grid(N);
            gauss_seidel_serial(seq, N, h2, 0.0, 1);
            printf("Ручная проверка узла (1,1), N=10, первая итерация с нулевой сетки.\n");
            printf("h = 1/(%d+1) = 1/11,  h^2 = 1/121 = %.10f,  f = 1,  соседи = 0\n", N, h2);
            printf("u[1,1] = (0 + 0 + 0 + 0 - h^2) / 4 = %.10f\n", expect);
            printf("Формула -1/484 = %.10f\n", -1.0 / 484.0);
            printf("MPI = %.10f,  последовательный = %.10f,  |MPI - формула| = %.3e\n",
                   got, seq[1 * M + 1], fabs(got - expect));
            (void)one;
            free(seq);
        }
        free(local);
    }

    FILE* csv = nullptr;
    if (rank == 0) {
        csv = fopen("results/seminar10_gs.csv", "a");
        if (!csv) {
            perror("results/seminar10_gs.csv");
            MPI_Abort(MPI_COMM_WORLD, 1);
        }
        printf("\nprocesses=%d\n", size);
        printf("%6s %12s %12s %10s %8s %8s %12s\n",
               "N", "MPI, с", "посл., с", "ускорение", "ит.MPI", "ит.посл", "max|разность|");
    }

    for (int s = 0; s < n_sizes; s++) {
        int N = sizes[s];
        double h2 = 1.0 / (N + 1) / (N + 1);
        Strip mine = strip_for(rank, size, N);
        int M = N + 2;
        double* local = (double*)calloc((size_t)(mine.count + 2) * M, sizeof(double));
        double* full = nullptr;
        double* seq_grid = nullptr;
        if (!local) MPI_Abort(MPI_COMM_WORLD, 1);
        if (rank == 0) {
            full = alloc_grid(N);
            seq_grid = alloc_grid(N);
        }

        Run serial;
        serial.seconds = 0;
        serial.iters = 0;
        serial.dmax = 0;
        serial.umin = 0;
        if (rank == 0) {
            // Прогрев не входит в замер. Сетка каждый раз с нуля:
            // иначе останется решение прошлого прогона и цикл сразу остановится.
            gauss_seidel_serial(seq_grid, N, h2, eps, 1000000);
            serial.seconds = 1e300;
            for (int r = 0; r < repeats; r++) {
                memset(seq_grid, 0, (size_t)M * M * sizeof(double));
                Run cur = gauss_seidel_serial(seq_grid, N, h2, eps, 1000000);
                if (cur.seconds < serial.seconds) serial = cur;
            }
        }

        // Такой же прогрев у параллельной версии. Все процессы заходят вместе.
        once_parallel(local, N, rank, size, h2, eps, 1000000);
        Run best;
        best.seconds = 1e300;
        best.iters = 0;
        best.dmax = 0;
        best.umin = 0;
        for (int r = 0; r < repeats; r++) {
            Run cur = once_parallel(local, N, rank, size, h2, eps, 1000000);
            if (rank == 0 && cur.seconds < best.seconds) best = cur;
        }
        // В local осталась сетка последнего прогона. Итераций столько же, сколько в лучшем.
        gather_grid(local, full, N, rank, size);

        if (rank == 0) {
            double diff = max_diff(full, seq_grid, N);
            double umin = grid_min(full, N);
            double speedup = serial.seconds / best.seconds;
            printf("%6d %12.6f %12.6f %10.4f %8d %8d %12.3e\n",
                   N, best.seconds, serial.seconds, speedup, best.iters, serial.iters, diff);
            fprintf(csv, "%d,%d,%.8f,%.8f,%.6f,%d,%d,%.6e,%.8f,%.3e\n",
                    N, size, best.seconds, serial.seconds, speedup,
                    best.iters, serial.iters, best.dmax, umin, diff);
            fflush(csv);
            fflush(stdout);
            free(full);
            free(seq_grid);
        }
        free(local);
    }

    if (rank == 0) {
        fclose(csv);
        printf("CSV: results/seminar10_gs.csv\n");
    }
    MPI_Finalize();
    return 0;
}

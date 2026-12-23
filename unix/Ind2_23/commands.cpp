#include "commands.h"
#include <algorithm>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <ctime>
#include <deque>
#include <dirent.h>
#include <fstream>
#include <grp.h>
#include <iostream>
#include <pwd.h>
#include <sys/stat.h>
#include <unistd.h>
#ifdef __APPLE__
#include <sys/sysctl.h>
#include <mach/mach.h>
#endif
using namespace std;

// perror выводит в stderr имя объекта и причину ошибки по текущему errno.
static int error(const string &s) {
    perror(s.c_str());
    return 1;
}

// Атрибуты самого объекта, включая символические ссылки.
static int show(const string &path, const string &name, bool detail, bool inode) {
    struct stat s;
    if (lstat(path.c_str(), &s)) return error(path);
    if (inode) cout << s.st_ino << " ";
    if (detail) {
        // Первый символ обозначает тип файла, следующие девять — права владельца, группы и остальных.
        mode_t m = s.st_mode;
        string mode = "----------";
        mode[0] = S_ISDIR(m)?'d':S_ISLNK(m)?'l':S_ISCHR(m)?'c':S_ISBLK(m)?'b':
                  S_ISFIFO(m)?'p':S_ISSOCK(m)?'s':'-';
        // Сдвигаем маску от права чтения владельца (0400) до выполнения остальными (0001).
        for (int i=0; i<9; ++i)
            if (m & (0400 >> i)) mode[i+1] = "rwx"[i%3];
        // Специальные биты могут заменить x или дефис в соответствующей тройке прав.
        if (m & S_ISUID) mode[3] = m & 0100 ? 's':'S';
        if (m & S_ISGID) mode[6] = m & 0010 ? 's':'S';
        if (m & S_ISVTX) mode[9] = m & 0001 ? 't':'T';
        // Переводим числовые UID и GID в имена. Если записи нет, печатаем номер.
        auto u = getpwuid(s.st_uid);
        auto g = getgrgid(s.st_gid);
        char date[32] = "?";
        if (auto t = localtime(&s.st_mtime)) strftime(date,sizeof date,"%F %R",t);
        cout << mode << " " << s.st_nlink << " " << (u?u->pw_name:to_string(s.st_uid))
             << " " << (g?g->gr_name:to_string(s.st_gid)) << " " << s.st_size << " " << date << " ";
    }
    cout << name << '\n';
    return 0;
}

// ls принимает отдельные и объединённые флаги, например -l -a и -la.
static int listFiles(const Args &a) {
    string flags;
    Args paths;
    bool options = true;
    for (size_t i=1; i<a.size(); ++i) {
        // После -- даже имя, начинающееся с дефиса, считаем путём.
        if (options && a[i]=="--") options=false;
        else if (options && a[i].size()>1 && a[i][0]=='-') flags += a[i].substr(1);
        else paths.push_back(a[i]);
    }
    if (flags.find_first_not_of("lai")!=string::npos) {
        cerr << "ls [-lai] [PATH ...]\n";
        return 2;
    }
    bool all=flags.find('a')!=string::npos, detail=flags.find('l')!=string::npos;
    bool inode=flags.find('i')!=string::npos;
    if (paths.empty()) paths.push_back(".");
    int rc=0;
    for (const auto &p:paths) {
        struct stat st;
        if (lstat(p.c_str(),&st)) { rc=error(p); continue; }
        // Для файла выводим одну запись. Для каталога читаем его содержимое.
        if (!S_ISDIR(st.st_mode)) { rc |= show(p,p,detail,inode); continue; }
        // opendir открывает каталог, readdir возвращает очередную запись, closedir освобождает ресурс.
        DIR *d=opendir(p.c_str());
        if (!d) { rc=error(p); continue; }
        Args names;
        errno=0;
        while (auto e=readdir(d))
            // Без -a пропускаем все имена с точкой в начале, включая . и ..
            if (all || e->d_name[0]!='.') names.emplace_back(e->d_name);
        if (errno) rc=error(p);
        closedir(d);
        // Порядок записей на диске произвольный, поэтому сортируем имена перед выводом.
        sort(names.begin(), names.end());
        if (paths.size()>1) cout << p << ":\n";
        for (const auto &n:names) rc |= show(p+"/"+n,n,detail,inode);
    }
    return rc;
}

// Храним только последние N строк, поэтому работает и ввод из канала.
static int tail(const Args &a) {
    size_t i=1, count=10;
    if (i<a.size() && a[i].size()>1 && a[i][0]=='-' && a[i]!="--") {
        // Поддерживаются формы -n 3, -n3 и -3. По умолчанию выводятся 10 строк.
        string n=a[i++].substr(1);
        if (n=="n" && i<a.size()) n=a[i++];
        else if (n[0]=='n') n.erase(0,1);
        errno=0;
        count=strtoul(n.c_str(),nullptr,10);
        if (errno || n.empty() || n.find_first_not_of("0123456789")!=string::npos) {
            cerr << "tail [-n N] [FILE ...]\n";
            return 2;
        }
    }
    if (i<a.size() && a[i]=="--") ++i;
    Args files(a.begin()+i,a.end());
    if (files.empty()) files.push_back("-");
    int rc=0;
    for (const auto &file:files) {
        ifstream f;
        if (file!="-") {
            f.open(file);
            if (!f) { rc=error(file); continue; }
        }
        // Дефис означает стандартный ввод. В конвейере он подключён к предыдущей команде.
        istream &in=file=="-"?cin:f;
        deque<string> lines;
        string line;
        while (count && getline(in,line)) {
            // getline убирает перевод строки. Восстанавливаем его, если он был в исходных данных.
            if (!in.eof()) line+='\n';
            lines.push_back(line);
            // При переполнении очереди удаляем самую старую строку.
            if (lines.size()>count) lines.pop_front();
        }
        if (in.bad()) rc=error(file);
        if (files.size()>1) cout << "==> " << file << " <==\n";
        for (const auto &s:lines) cout << s;
    }
    return rc;
}

// ps выводит PID процесса, PID его родителя и имя программы.
static int processes() {
    cout << "PID\tPPID\tCOMMAND\n";
#ifdef __APPLE__
    // В macOS сначала запрашиваем размер таблицы процессов, затем заполняем буфер.
    // Запас нужен на случай появления новых процессов между запросами.
    int key[]={CTL_KERN,KERN_PROC,KERN_PROC_ALL,0};
    size_t bytes=0;
    if (sysctl(key,4,nullptr,&bytes,nullptr,0)) return error("sysctl");
    vector<kinfo_proc> procs(bytes/sizeof(kinfo_proc)+128);
    bytes=procs.size()*sizeof(kinfo_proc);
    if (sysctl(key,4,procs.data(),&bytes,nullptr,0)) return error("sysctl");
    for (size_t i=0; i<bytes/sizeof(kinfo_proc); ++i) {
        auto &p=procs[i];
        cout << p.kp_proc.p_pid << '\t' << p.kp_eproc.e_ppid << '\t' << p.kp_proc.p_comm << '\n';
    }
#else
    // В Linux каждому видимому процессу соответствует каталог /proc с именем из цифр.
    DIR *d=opendir("/proc");
    if (!d) return error("/proc");
    while (auto e=readdir(d)) {
        string pid=e->d_name;
        if (pid.find_first_not_of("0123456789")!=string::npos) continue;
        // Процесс может завершиться до открытия status. Тогда цикл чтения просто пропустит его.
        ifstream f("/proc/"+pid+"/status");
        string line,name;
        while (getline(f,line)) {
            if (line.rfind("Name:",0)==0) name=line.substr(6);
            if (line.rfind("PPid:",0)==0) {
                cout << pid << '\t' << line.substr(6) << '\t' << name << '\n';
                break;
            }
        }
    }
    closedir(d);
#endif
    return 0;
}

// free ведёт расчёты в КиБ, а выводит целые МиБ. Использовано = всего минус доступно.
static int memoryInfo() {
    unsigned long long total=0, unused=0, available=0;
#ifdef __APPLE__
    size_t len=sizeof total;
    if (sysctlbyname("hw.memsize",&total,&len,nullptr,0)) return error("hw.memsize");
    // В macOS объём ОЗУ получаем в байтах, а статистику памяти — в страницах.
    vm_statistics64_data_t vm{};
    mach_msg_type_number_t n=HOST_VM_INFO64_COUNT;
    auto host=mach_host_self();
    auto result=host_statistics64(host,HOST_VM_INFO64,(host_info64_t)&vm,&n);
    mach_port_deallocate(mach_task_self(),host);
    if (result!=KERN_SUCCESS) { cerr << mach_error_string(result) << '\n'; return 1; }
    total/=1024;
    unused=uint64_t(vm.free_count)*getpagesize()/1024;
    // Оценка доступной памяти с учётом неактивных страниц.
    available=unused+uint64_t(vm.inactive_count)*getpagesize()/1024;
#else
    // Linux сообщает значения в КиБ. MemAvailable учитывает и часть освобождаемого кеша.
    ifstream f("/proc/meminfo");
    if (!f) return error("/proc/meminfo");
    string key,line;
    unsigned long long value;
    while (f>>key>>value) {
        getline(f,line);
        if (key=="MemTotal:") total=value;
        if (key=="MemFree:") unused=value;
        if (key=="MemAvailable:") available=value;
    }
    if (!available) available=unused;
#endif
    cout << "MiB\ttotal\tused\tfree\tavailable\nMem:\t" << total/1024 << '\t'
         << (total-min(total,available))/1024 << '\t' << unused/1024 << '\t' << available/1024 << '\n';
    return 0;
}

// Выбираем команду по полному имени. Возвращаем 0 при успехе и положительный код при ошибке.
int builtin(const Args &a) {
    const string &cmd=a[0];
    if (cmd=="ls") return listFiles(a);
    if (cmd=="tail") return tail(a);
    if (cmd=="ps") return processes();
    if (cmd=="free") return memoryInfo();
    if (cmd=="pwd" || cmd=="cd") {
        if (cmd=="cd") {
            if (a.size()>2) { cerr << "cd [DIR]\n"; return 2; }
            // Без аргументов cd использует домашний каталог из окружения.
            const char *path=a.size()==2?a[1].c_str():getenv("HOME");
            if (!path) { cerr << "cd: HOME не задана\n"; return 1; }
            if (chdir(path)) return error(path);
        }
        // getcwd возвращает фактический путь. Освобождаем выделенную под него память через free.
        char *cwd=getcwd(nullptr,0);
        if (!cwd) return error("getcwd");
        if (cmd=="pwd") cout << cwd << '\n';
        // После chdir обновляем PWD, чтобы последующие команды видели новый путь.
        int rc=cmd=="cd" && setenv("PWD",cwd,1) ? error("PWD"):0;
        free(cwd);
        return rc;
    }
    if (cmd=="rm" || cmd=="mkdir" || cmd=="rmdir") {
        size_t start=a.size()>1 && a[1]=="--"?2:1;
        if (start>=a.size()) { cerr << cmd << ": требуется путь\n"; return 2; }
        int rc=0;
        for (size_t i=start; i<a.size(); ++i) {
            const char *p=a[i].c_str();
            if (start==1 && a[i].size()>1 && *p=='-') {
                cerr << cmd << ": неизвестный параметр " << p << '\n'; return 2;
            }
            // unlink удаляет имя файла, mkdir создаёт каталог с учётом umask,
            // rmdir удаляет только пустой каталог. Ошибка одного пути не отменяет обработку остальных.
            int result=cmd=="rm"?unlink(p):cmd=="mkdir"?mkdir(p,0777):rmdir(p);
            if (result) rc=error(p);
        }
        return rc;
    }
    return -1;
}

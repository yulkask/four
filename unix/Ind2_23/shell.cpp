#include "commands.h"
#include <cctype>
#include <cstdio>
#include <cstdlib>
#include <fstream>
#include <iostream>
#include <stdexcept>
#include <sys/wait.h>
#include <unistd.h>
using namespace std;

// Разбираем строку перед каждым выполнением, чтобы видеть актуальные переменные.
static vector<Args> parse(const string &s, int status) {
    // Каждый элемент — отдельная команда между символами 
    vector<Args> pipeline(1);
    string word;
    char quote=0;
    bool started=false;
    // Завершаем аргумент. Флаг started сохраняет даже пустую строку в кавычках.
    auto finish=[&] {
        if (started) pipeline.back().push_back(word);
        started=false;
        word.clear();
    };
    for (size_t i=0; i<s.size(); ++i) {
        char c=s[i];
        if (!quote && c=='#' && !started) break;
        // Пробелы и 
        //  разделяют аргументы и команды только вне кавычек.
        if (!quote && (isspace((unsigned char)c) || c=='|')) {
            finish();
            if (c=='|') {
                if (pipeline.back().empty()) throw runtime_error("пустая команда перед |");
                pipeline.emplace_back();
            }
            continue;
        }
        started=true;
        // Парные кавычки убираем. В одинарных кавычках все символы остаются буквальными.
        if (quote && c==quote) quote=0;
        else if (!quote && (c=='\'' || c=='"')) quote=c;
        else if (quote!='\'' && c=='\\') {
            if (++i==s.size()) throw runtime_error("нет символа после \\");
            if (quote && string("\"$\\").find(s[i])==string::npos) word+='\\';
            word+=s[i];
        } else if (quote!='\'' && c=='$') {
            // Подставляем код предыдущей команды ($?) или значение переменной ($HOME, ${HOME}).
            if (s[i+1]=='?') { word+=to_string(status); ++i; continue; }
            bool braces=s[i+1]=='{';
            if (braces) ++i;
            size_t begin=i+1;
            while (isalnum((unsigned char)s[i+1]) || s[i+1]=='_') ++i;
            string name=s.substr(begin,i+1-begin);
            if (braces && (name.empty() || s[++i]!='}')) throw runtime_error("ошибка в имени переменной");
            if (name.empty()) word+='$';
            else if (auto v=getenv(name.c_str())) word+=v;
        } else word+=c;
    }
    if (quote) throw runtime_error("незакрытые кавычки");
    finish();
    if (pipeline.back().empty() && pipeline.size()>1) throw runtime_error("пустая команда после |");
    return pipeline;
}

// exit сбрасывает флаг, чтобы прекратить выполнение блока и чтение новых строк.
static bool active=true;
// Здесь обрабатываем команды управления оболочкой, остальные проверяем в commands.cpp.
static int local(const Args &a) {
    if (a[0]=="exit") { active=false; return 0; }
    if (a[0]=="export") {
        if (a.size()!=2 || !a[1].find('=') || a[1].find('=')==string::npos) {
            cerr << "export NAME=VALUE\n"; return 2;
        }
        auto pos=a[1].find('=');
        // Значение после первого знака равенства записывается в окружение и наследуется потомками.
        if (setenv(a[1].substr(0,pos).c_str(),a[1].c_str()+pos+1,1)) {
            perror("export"); return 1;
        }
        return 0;
    }
    return builtin(a);
}

static int execute(const string &line, int status) {
    auto pipes=parse(line,status);
    if (pipes[0].empty()) return status;
    // Одиночная встроенная команда меняет состояние самого интерпретатора.
    if (pipes.size()==1) {
        int rc=local(pipes[0]);
        if (rc>=0) return rc;
    }
    // Перед fork сбрасываем буфер, иначе его копия может быть напечатана повторно.
    cout.flush();
    vector<pid_t> children;
    // Храним только конец чтения предыдущего канала. -1 означает обычный стандартный ввод.
    int input=-1;
    for (size_t i=0; i<pipes.size(); ++i) {
        // Для всех звеньев, кроме последнего, создаём канал к соседу справа.
        // fd[0] служит для чтения, fd[1] — для записи.
        int fd[2]={-1,-1};
        if (i+1<pipes.size() && pipe(fd)) { perror("pipe"); break; }
        // fork возвращает ребёнку 0, родителю PID ребёнка, при ошибке — отрицательное число.
        pid_t pid=fork();
        if (pid==0) {
            // dup2 подключает предыдущий канал к stdin (0), следующий — к stdout (1).
            if ((input>=0 && dup2(input,0)<0) || (fd[1]>=0 && dup2(fd[1],1)<0)) {
                perror("dup2"); _exit(1);
            }
            if (input>=0) close(input);
            // После dup2 исходные дескрипторы больше не нужны. Лишний открытый конец
            // записи помешал бы читателю получить признак конца данных (EOF).
            if (fd[0]>=0) { close(fd[0]); close(fd[1]); }
            auto &args=pipes[i];
            // В конвейере даже встроенная команда работает в дочернем процессе.
            if (pipes.size()>1) {
                int rc=local(args);
                if (rc>=0) { cout.flush(); _exit(rc); }
            }
            // execvp нужен массив указателей на строки, завершённый нулевым указателем.
            vector<char*> argv;
            for (auto &arg:args) argv.push_back(arg.data());
            argv.push_back(nullptr);
            // execvp ищет программу по PATH и заменяет образ процесса. Возвращается только при ошибке.
            execvp(argv[0],argv.data());
            int rc=errno==ENOENT?127:126;
            perror(argv[0]);
            _exit(rc);
        }
        // Родитель передаёт следующему ребёнку только конец чтения нового канала.
        if (pid<0) perror("fork");
        if (input>=0) close(input);
        if (fd[1]>=0) close(fd[1]);
        input=fd[0];
        if (pid<0) break;
        children.push_back(pid);
    }
    if (input>=0) close(input);
    // Все звенья уже работают одновременно. Код возврата берём у последнего.
    int rc=1;
    for (auto pid:children) {
        int w;
        pid_t result;
        // Забираем статус ребёнка. Если ожидание прервал сигнал, повторяем вызов.
        do { result=waitpid(pid,&w,0); } while (result<0 && errno==EINTR);
        if (result<0) { perror("waitpid"); rc=1; }
        else rc=WIFEXITED(w)?WEXITSTATUS(w):128+WTERMSIG(w);
    }
    return children.size()==pipes.size()?rc:1;
}

// op — вид инструкции, command — команда или условие, jump — индекс перехода,
// number — номер исходной строки для сообщений об ошибках.
struct Line {
    string op, command;
    size_t jump, number;
};

// Убираем отступы и символ возврата каретки из файлов с окончаниями строк Windows.
static string trim(const string &s) {
    auto first=s.find_first_not_of(" \t\r");
    return first==string::npos?"":s.substr(first,s.find_last_not_of(" \t\r")-first+1);
}

// Стек хранит начало каждого незавершённого блока, в том числе вложенного.
static int run(istream &in, bool interactive) {
    vector<Line> program;
    vector<size_t> blocks;
    string s;
    size_t number=0;
    int status=0;
    try {
        while (active) {
            if (interactive) cout << (blocks.empty()?"unix23$ ":"> ") << flush;
            if (!getline(in,s)) break;
            ++number;
            s=trim(s);
            if (s.empty() || s[0]=='#') continue;
            string op=s.substr(0,s.find_first_of(" \t"));
            if (op=="IF" || op=="THEN" || op=="ELSE" || op=="FI" ||
                op=="WHILE" || op=="DO" || op=="DONE")
                for (auto &c:op) c=tolower(c);
            size_t index=program.size();
            if (op=="if" || op=="while") {
                string condition=trim(s.substr(op.size()));
                string marker=op=="if"?"then":"do";
                // Допускаем отдельную строку then или do и краткую запись с точкой с запятой.
                auto sep=condition.rfind(';');
                if (sep!=string::npos && trim(condition.substr(sep+1))==marker)
                    condition=trim(condition.substr(0,sep));
                if (condition.empty()) throw runtime_error("нет условия");
                blocks.push_back(index);
                program.push_back({op,condition,0,number});
            } else if (op=="then" || op=="do" || op=="else" || op=="fi" || op=="done") {
                if (blocks.empty()) throw runtime_error("лишнее слово "+op);
                auto start=blocks.back();
                auto &head=program[start];
                if (op=="then" || op=="do") {
                    if (index!=start+1 || head.op!=(op=="then"?"if":"while"))
                        throw runtime_error("неожиданное слово "+op);
                    continue;
                }
                if ((op=="else" && head.op!="if") ||
                    (op=="done" && head.op!="while") ||
                    (op=="fi" && head.op!="if" && head.op!="else"))
                    throw runtime_error("неожиданное слово "+op);
                // При ложном условии переходим за else, fi или done. Ветка else после
                // выполненного then должна пропустить альтернативную часть до конца fi.
                head.jump=index+1;
                blocks.pop_back();
                if (op=="else") blocks.push_back(index);
                // done возвращает управление к проверке while. fi переходит к следующей строке.
                program.push_back({op,"",op=="done"?start:index+1,number});
            } else program.push_back({"cmd",s,0,number});

            // Ждём закрытия внешнего блока, чтобы знать все адреса переходов.
            if (!blocks.empty()) continue;
            // pc — индекс выполняемой инструкции. При возврате на while условие вычисляется заново.
            for (size_t pc=0; active && pc<program.size();) {
                const auto &line=program[pc];
                if (line.command.empty()) { pc=line.jump; continue; }
                try { status=execute(line.command,status); }
                catch (const runtime_error &e) {
                    cerr << "Строка " << line.number << ": " << e.what() << '\n';
                    status=2;
                    break;
                }
                ++pc;
                // Успешная команда возвращает 0. Ненулевой код условия означает переход.
                if (line.op!="cmd" && status!=0) { pc=line.jump; status=0; }
            }
            program.clear();
        }
        if (!blocks.empty()) throw runtime_error("незавершённый блок");
    } catch (const runtime_error &e) {
        cerr << "Строка " << number << ": " << e.what() << '\n';
        return 2;
    }
    return status;
}

// С аргументом читаем скрипт из файла. Без аргумента читаем stdin.
// isatty включает приглашение только при работе с терминалом.
int main(int argc,char **argv) {
    if (argc>2) { cerr << "shell23 [SCRIPT]\n"; return 2; }
    if (argc==2) {
        ifstream file(argv[1]);
        if (!file) { perror(argv[1]); return 1; }
        return run(file,false);
    }
    // Не считываем заранее данные, которые могут понадобиться дочерней программе.
    setvbuf(stdin,nullptr,_IONBF,0);
    return run(cin,isatty(0));
}

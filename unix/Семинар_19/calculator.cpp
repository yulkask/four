/*
 * Клиент калькулятора.
 *
 * Раскладка — QGridLayout, как на схеме в задании.
 * Пока пользователь набирает число и выбирает знак, на сервер ничего
 * не уходит. Нажатие «=» (и цепочка вроде 1 + 2 +) вызывает одну из
 * процедур ADD, SUB, MUL, DIV. Ответ рисуется на индикаторе.
 *
 * Сервер должен уже слушать localhost. Связь ищет rpcbind.
 * Заглушки add_1, sub_1, mul_1 и div_1 лежат в calc_clnt.c:
 * каждая упаковывает два числа в XDR и возвращает указатель
 * на свой static-буфер. Следующий вызов той же процедуры его перезапишет.
 */

#include "calculator.h"

#include <QGridLayout>
#include <QKeyEvent>
#include <QLineEdit>
#include <QPushButton>
#include <QFont>
#include <QSizePolicy>

#include <cmath>

/* calc.h написан rpcgen на C. Без extern "C" компоновщик C++ не найдёт add_1. */
extern "C" {
#include "calc.h"
}

namespace {

QString formatNumber(double value)
{
	/* 'g' убирает хвостовые нули: 4, а не 4.000000. 12 знаков хватает double. */
	return QString::number(value, 'g', 12);
}

} // namespace

Calculator::Calculator(QWidget *parent)
	: QWidget(parent)
	, display(new QLineEdit(QStringLiteral("0"), this))
	, left(0.0)
	, pending(OpNone)
	, typing(false)
	, failed(false)
{
	setWindowTitle(QStringLiteral("Calculator"));

	/* Индикатор только показывает число. Ввод идёт кнопками и клавиатурой. */
	display->setReadOnly(true);
	display->setAlignment(Qt::AlignRight);
	display->setMaxLength(32);
	display->setMinimumHeight(52);
	QFont displayFont(QStringLiteral("Menlo"), 26);
	displayFont.setStyleHint(QFont::Monospace);
	display->setFont(displayFont);

	auto *grid = new QGridLayout(this);
	grid->setSpacing(6);
	grid->setContentsMargins(12, 12, 12, 12);
	/* Строка 0 — индикатор на все четыре столбца, как верхняя клетка макета. */
	grid->addWidget(display, 0, 0, 1, 4);

	/* Кнопки цифр и знаков: подпись и клетка сетки, строки считаются с нуля. */
	const struct {
		const char *text;
		int row;
		int col;
	} keys[] = {
		{"7", 2, 0}, {"8", 2, 1}, {"9", 2, 2}, {"/", 2, 3},
		{"4", 3, 0}, {"5", 3, 1}, {"6", 3, 2}, {"*", 3, 3},
		{"1", 4, 0}, {"2", 4, 1}, {"3", 4, 2}, {"-", 4, 3},
		{"0", 5, 0}, {".", 5, 1}, {"=", 5, 2}, {"+", 5, 3},
	};

	/* Одна кнопка: растягивается вместе с окном и сразу встаёт в сетку. */
	auto place = [this, grid](const QString &text, int row, int col) {
		auto *button = new QPushButton(text, this);
		button->setMinimumSize(64, 48);
		button->setSizePolicy(QSizePolicy::Expanding, QSizePolicy::Expanding);
		button->setFont(QFont(font().family(), 16));
		grid->addWidget(button, row, col);
		return button;
	};

	/* CE стоит одна в строке 1, столбец 3. Слева от неё клетки пустые. */
	auto *ce = place(QStringLiteral("CE"), 1, 3);
	connect(ce, &QPushButton::clicked, this, [this](bool) { clearClicked(); });

	for (const auto &key : keys) {
		auto *button = place(QString::fromLatin1(key.text), key.row, key.col);
		const QString label = button->text();
		/* Подпись запоминается в лямбде: по ней выбирается обработчик. */
		connect(button, &QPushButton::clicked, this, [this, label](bool) {
			if (label[0].isDigit())
				digitClicked(label[0].digitValue());
			else if (label == QLatin1String("."))
				dotClicked();
			else if (label == QLatin1String("="))
				equalClicked();
			else if (label == QLatin1String("+"))
				opClicked(OpAdd);
			else if (label == QLatin1String("-"))
				opClicked(OpSub);
			else if (label == QLatin1String("*"))
				opClicked(OpMul);
			else if (label == QLatin1String("/"))
				opClicked(OpDiv);
		});
	}

	/* Столбцы и ряды с кнопками делят свободное место поровну. */
	for (int column = 0; column < 4; ++column)
		grid->setColumnStretch(column, 1);
	for (int row = 2; row <= 5; ++row)
		grid->setRowStretch(row, 1);

	resize(320, 420);
}

/* Те же действия, что у кнопок, только с клавиатуры. */
void Calculator::keyPressEvent(QKeyEvent *event)
{
	switch (event->key()) {
	case Qt::Key_0: digitClicked(0); return;
	case Qt::Key_1: digitClicked(1); return;
	case Qt::Key_2: digitClicked(2); return;
	case Qt::Key_3: digitClicked(3); return;
	case Qt::Key_4: digitClicked(4); return;
	case Qt::Key_5: digitClicked(5); return;
	case Qt::Key_6: digitClicked(6); return;
	case Qt::Key_7: digitClicked(7); return;
	case Qt::Key_8: digitClicked(8); return;
	case Qt::Key_9: digitClicked(9); return;
	case Qt::Key_Period:
	case Qt::Key_Comma:
		dotClicked();
		return;
	case Qt::Key_Plus: opClicked(OpAdd); return;
	case Qt::Key_Minus: opClicked(OpSub); return;
	case Qt::Key_Asterisk: opClicked(OpMul); return;
	case Qt::Key_Slash: opClicked(OpDiv); return;
	case Qt::Key_Enter:
	case Qt::Key_Return:
	case Qt::Key_Equal:
		equalClicked();
		return;
	case Qt::Key_Escape:
	case Qt::Key_Backspace:
	case Qt::Key_Delete:
		clearClicked();
		return;
	default:
		QWidget::keyPressEvent(event);
	}
}

void Calculator::digitClicked(int digit)
{
	/* После ошибки первая же цифра начинает новый пример. */
	if (failed)
		clearClicked();

	/* Новое число заменяет то, что осталось на индикаторе после знака или «=». */
	if (!typing) {
		display->setText(QString::number(digit));
		typing = true;
		return;
	}

	const QString text = display->text();
	if (text == QLatin1String("0"))
		display->setText(QString::number(digit)); /* ведущий ноль не копим */
	else if (text.length() < display->maxLength())
		display->setText(text + QString::number(digit));
}

void Calculator::dotClicked()
{
	if (failed)
		clearClicked();

	/* Точка в начале числа даёт «0.», а не одну точку. */
	if (!typing) {
		display->setText(QStringLiteral("0."));
		typing = true;
		return;
	}
	/* Вторая точка в том же числе не нужна. */
	if (!display->text().contains(QLatin1Char('.')))
		display->setText(display->text() + QLatin1Char('.'));
}

void Calculator::opClicked(Op op)
{
	if (failed)
		return;

	/*
	 * Цепочка 12 + 3 - : первое действие тоже считается на сервере,
	 * иначе плюс пришлось бы выполнять в клиенте.
	 * Повторное нажатие знака без новой цифры только меняет операцию.
	 */
	if (pending != OpNone && typing) {
		if (!compute())
			return;
	} else if (!typing && pending == OpNone) {
		/* После «=» или сразу после запуска берём число с индикатора. */
		left = display->text().toDouble();
	} else if (pending == OpNone) {
		/* Первое число уже набрано, знак нажат впервые. */
		left = display->text().toDouble();
	}

	pending = op;
	typing = false; /* следующая цифра начнёт второе число */
}

void Calculator::equalClicked()
{
	/* Без знака считать нечего: одно число на сервер не отправляется. */
	if (failed || pending == OpNone)
		return;
	if (!compute())
		return;
	pending = OpNone;
	typing = false;
}

void Calculator::clearClicked()
{
	/* В макете нет отдельной кнопки C, поэтому CE сбрасывает весь пример. */
	display->setText(QStringLiteral("0"));
	left = 0.0;
	pending = OpNone;
	typing = false;
	failed = false;
}

bool Calculator::compute()
{
	/* Второе число — то, что сейчас на индикаторе. */
	const double right = display->text().toDouble();
	calc_args args;
	args.a = left;
	args.b = right;

	/*
	 * clnt_create каждый раз спрашивает rpcbind и открывает TCP.
	 * Так клиент находит сервер, даже если тот запустили после окна.
	 * const_cast нужен потому, что старый API RPC принимает char *, не const.
	 */
	CLIENT *client = clnt_create(const_cast<char *>("localhost"),
				     CALCPROG, CALCVERS, const_cast<char *>("tcp"));
	if (client == nullptr) {
		showError(QStringLiteral("Нет связи с сервером"));
		return false;
	}

	/* Знак выбирает процедуру. Сами add_1 и остальные лежат в calc_clnt.c. */
	calc_res *result = nullptr;
	switch (pending) {
	case OpAdd: result = add_1(&args, client); break;
	case OpSub: result = sub_1(&args, client); break;
	case OpMul: result = mul_1(&args, client); break;
	case OpDiv: result = div_1(&args, client); break;
	case OpNone:
		clnt_destroy(client);
		return false;
	}

	if (result == nullptr) {
		showError(QStringLiteral("Ошибка вызова RPC"));
		clnt_destroy(client);
		return false;
	}

	/* Копия до clnt_destroy: заглушка держит ответ в своём static-буфере. */
	const int status = result->status;
	const double value = result->value;
	clnt_destroy(client);

	if (status != 0) {
		showError(QStringLiteral("Деление на 0"));
		return false;
	}

	/* Результат становится левым числом для следующего знака. */
	left = value;
	showNumber(value);
	return true;
}

void Calculator::showNumber(double value)
{
	/* Переполнение double на индикатор числом не выводится. */
	if (!std::isfinite(value)) {
		showError(QStringLiteral("Ошибка"));
		return;
	}
	failed = false;
	display->setText(formatNumber(value));
}

void Calculator::showError(const QString &text)
{
	failed = true;
	typing = false;
	pending = OpNone; /* незавершённый знак после ошибки больше не действует */
	display->setText(text);
}

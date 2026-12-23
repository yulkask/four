#ifndef CALCULATOR_H
#define CALCULATOR_H

#include <QWidget>

class QLineEdit;
class QGridLayout;

/*
 * Окно калькулятора. Сетка совпадает с макетом из задания:
 * индикатор на всю ширину, CE в правом столбце, дальше цифры и знаки.
 * Арифметика в этом классе не выполняется: по «=» уходит вызов RPC.
 */
class Calculator : public QWidget
{
	Q_OBJECT

public:
	explicit Calculator(QWidget *parent = nullptr);

protected:
	/* Цифры, знаки, Enter и Escape с клавиатуры. */
	void keyPressEvent(QKeyEvent *event) override;

private:
	/* Какой знак сейчас ждёт второго числа. OpNone — знака ещё нет. */
	enum Op { OpNone, OpAdd, OpSub, OpMul, OpDiv };

	void digitClicked(int digit);
	void dotClicked();
	void opClicked(Op op);
	void equalClicked();
	void clearClicked();
	bool compute(); /* один вызов RPC, false — ошибка уже показана */
	void showNumber(double value);
	void showError(const QString &text);

	QLineEdit *display;
	double left;    /* первое число, оно же результат прошлого действия */
	Op pending;
	bool typing; /* сейчас дописываются цифры нового числа */
	bool failed; /* на индикаторе текст ошибки, а не число */
};

#endif

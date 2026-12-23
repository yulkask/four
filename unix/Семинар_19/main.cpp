/*
 * Точка входа клиента.
 * QApplication держит цикл событий Qt: окно живёт, пока его не закроют.
 * Сам калькулятор — класс Calculator, сервер в этот процесс не входит.
 */

#include <QApplication>

#include "calculator.h"

int main(int argc, char *argv[])
{
	QApplication app(argc, argv);
	Calculator calculator;
	calculator.show();
	return app.exec();
}

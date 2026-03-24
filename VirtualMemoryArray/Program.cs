using System;
using System.IO;
using System.Text;

namespace VirtualMemorySimulator
{
    class Program
    {
        private static IVirtualMemoryArray? vma = null;
        private static string currentType = "";
        private const string PROMPT = "VM> ";

        static void Main(string[] args)
        {
            Console.WriteLine("Моделирование системы управления виртуальной памятью");
            Console.WriteLine("Поддерживаемые типы: int, char(длина), varchar(макс_длина)");
            Console.WriteLine("Введите 'Help' для списка команд.");

            bool exit = false;
            while (!exit)
            {
                Console.Write(PROMPT);
                string? input = Console.ReadLine()?.Trim();
                if (string.IsNullOrEmpty(input)) continue;

                string command = input.Split(' ')[0].ToLower();
                string arguments = input.Length > command.Length ? input.Substring(command.Length).Trim() : "";

                try
                {
                    switch (command)
                    {
                        case "create":
                            CmdCreate(arguments);
                            break;
                        case "open":
                            CmdOpen(arguments);
                            break;
                        case "input":
                            CmdInput(arguments);
                            break;
                        case "print":
                            CmdPrint(arguments);
                            break;
                        case "help":
                            CmdHelp(arguments);
                            break;
                        case "exit":
                            exit = true;
                            if (vma != null)
                            {
                                vma.Close();
                                vma.Dispose();
                            }
                            Console.WriteLine("Программа завершена.");
                            break;
                        default:
                            Console.WriteLine($"Неизвестная команда: {command}. Введите 'Help'.");
                            break;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"ОШИБКА: {ex.Message}");
                }
            }
        }
        static void ProcessCreateCommand(string fileName, string typeName, string? lengthStr)
        {
            // Проверяем существование файла
            if (File.Exists(fileName))
            {
                Console.Write($"Файл '{fileName}' уже существует. Перезаписать? (y/n): ");
                string? answer = Console.ReadLine()?.Trim().ToLower();
                if (answer != "y" && answer != "yes" && answer != "да")
                {
                    Console.WriteLine("Операция отменена.");
                    return;
                }
                File.Delete(fileName);

                // Для varchar удаляем также .dat файл
                if (typeName == "varchar")
                {
                    string dataFile = Path.ChangeExtension(fileName, ".dat");
                    if (File.Exists(dataFile)) File.Delete(dataFile);
                }
            }

            try
            {
                if (typeName == "int")
                {
                    CreateIntArray(fileName);
                }
                else if (typeName == "char")
                {
                    if (lengthStr == null || !int.TryParse(lengthStr, out int stringLength) || stringLength <= 0)
                    {
                        Console.WriteLine("Ошибка: длина строки должна быть положительным целым числом.");
                        return;
                    }

                    Console.Write("Введите размерность массива (целое число > 10000): ");
                    string? sizeInput = Console.ReadLine()?.Trim();
                    if (!long.TryParse(sizeInput, out long arraySize) || arraySize <= 10000)
                    {
                        Console.WriteLine("Ошибка: размерность должна быть целым числом больше 10000.");
                        return;
                    }

                    vma = new VirtualMemoryArrayChar(fileName, arraySize, stringLength);
                    currentType = $"char({stringLength})";
                    Console.WriteLine($"Виртуальный массив char[{stringLength}] '{fileName}' создан и открыт.");
                    Console.WriteLine($"Размерность: {vma.ArraySize} элементов.");
                }
                else if (typeName == "varchar")
                {
                    if (lengthStr == null || !int.TryParse(lengthStr, out int maxLength) || maxLength <= 0)
                    {
                        Console.WriteLine("Ошибка: максимальная длина должна быть положительным целым числом.");
                        return;
                    }

                    Console.Write("Введите размерность массива (целое число > 10000): ");
                    string? sizeInput = Console.ReadLine()?.Trim();
                    if (!long.TryParse(sizeInput, out long arraySize) || arraySize <= 10000)
                    {
                        Console.WriteLine("Ошибка: размерность должна быть целым числом больше 10000.");
                        return;
                    }

                    vma = new VirtualMemoryArrayVarchar(fileName, arraySize, maxLength);
                    currentType = $"varchar({maxLength})";
                    Console.WriteLine($"Виртуальный массив varchar[{maxLength}] '{fileName}' создан и открыт.");
                    Console.WriteLine($"Размерность: {vma.ArraySize} элементов.");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Не удалось создать массив: {ex.Message}");
            }
        }

        static void CmdCreate(string args)
        {
            if (vma != null)
            {
                vma.Close();
                vma.Dispose();
                vma = null;
            }

            args = args.Trim();

            // Разделяем аргументы по пробелам
            string[] parts = args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

            if (parts.Length < 2)
            {
                Console.WriteLine("Неверный формат команды. Используйте:");
                Console.WriteLine("  Create имя_файла int");
                Console.WriteLine("  Create имя_файла char(длина)");
                Console.WriteLine("  Create имя_файла varchar(макс_длина)");
                return;
            }

            string fileName = parts[0];
            string typeSpec = parts[1].ToLower();

            // Проверяем тип
            if (typeSpec == "int")
            {
                // Создаем массив int
                CreateIntArray(fileName);
            }
            else if (typeSpec.StartsWith("char(") && typeSpec.EndsWith(")"))
            {
                // Извлекаем длину из char(20)
                string lengthStr = typeSpec.Substring(5, typeSpec.Length - 6);
                if (int.TryParse(lengthStr, out int stringLength) && stringLength > 0)
                {
                    CreateCharArray(fileName, stringLength);
                }
                else
                {
                    Console.WriteLine("Ошибка: длина строки должна быть положительным целым числом.");
                }
            }
            else if (typeSpec.StartsWith("varchar(") && typeSpec.EndsWith(")"))
            {
                // Извлекаем длину из varchar(100)
                string lengthStr = typeSpec.Substring(8, typeSpec.Length - 9);
                if (int.TryParse(lengthStr, out int maxLength) && maxLength > 0)
                {
                    CreateVarcharArray(fileName, maxLength);
                }
                else
                {
                    Console.WriteLine("Ошибка: максимальная длина должна быть положительным целым числом.");
                }
            }
            else
            {
                Console.WriteLine($"Неизвестный тип: {typeSpec}");
                Console.WriteLine("Допустимые форматы:");
                Console.WriteLine("  int");
                Console.WriteLine("  char(длина)");
                Console.WriteLine("  varchar(макс_длина)");
            }
        }

        static void CreateIntArray(string fileName)
        {
            // Проверка существования файла
            if (File.Exists(fileName))
            {
                Console.Write($"Файл '{fileName}' уже существует. Перезаписать? (y/n): ");
                string? answer = Console.ReadLine()?.Trim().ToLower();
                if (answer != "y" && answer != "yes" && answer != "да")
                {
                    Console.WriteLine("Операция отменена.");
                    return;
                }
                File.Delete(fileName);
            }

            Console.Write("Введите размерность массива (целое число > 10000): ");
            string? sizeInput = Console.ReadLine()?.Trim();
            if (!long.TryParse(sizeInput, out long arraySize) || arraySize <= 10000)
            {
                Console.WriteLine("Ошибка: размерность должна быть целым числом больше 10000.");
                return;
            }

            try
            {
                vma = new VirtualMemoryArrayInt(fileName, arraySize);
                currentType = "int";
                Console.WriteLine($"Виртуальный массив int '{fileName}' создан и открыт.");
                Console.WriteLine($"Размерность: {vma.ArraySize} элементов.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Не удалось создать массив: {ex.Message}");
            }
        }

        static void CreateCharArray(string fileName, int stringLength)
        {
            // Проверка существования файла
            if (File.Exists(fileName))
            {
                Console.Write($"Файл '{fileName}' уже существует. Перезаписать? (y/n): ");
                string? answer = Console.ReadLine()?.Trim().ToLower();
                if (answer != "y" && answer != "yes" && answer != "да")
                {
                    Console.WriteLine("Операция отменена.");
                    return;
                }
                File.Delete(fileName);
            }

            Console.Write("Введите размерность массива (целое число > 10000): ");
            string? sizeInput = Console.ReadLine()?.Trim();
            if (!long.TryParse(sizeInput, out long arraySize) || arraySize <= 10000)
            {
                Console.WriteLine("Ошибка: размерность должна быть целым числом больше 10000.");
                return;
            }

            try
            {
                vma = new VirtualMemoryArrayChar(fileName, arraySize, stringLength);
                currentType = $"char({stringLength})";
                Console.WriteLine($"Виртуальный массив char[{stringLength}] '{fileName}' создан и открыт.");
                Console.WriteLine($"Размерность: {vma.ArraySize} элементов.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Не удалось создать массив: {ex.Message}");
            }
        }

        static void CreateVarcharArray(string fileName, int maxLength)
        {
            // Проверка существования файла
            if (File.Exists(fileName))
            {
                Console.Write($"Файл '{fileName}' уже существует. Перезаписать? (y/n): ");
                string? answer = Console.ReadLine()?.Trim().ToLower();
                if (answer != "y" && answer != "yes" && answer != "да")
                {
                    Console.WriteLine("Операция отменена.");
                    return;
                }
                File.Delete(fileName);

                // Удаляем также .dat файл для varchar
                string dataFile = Path.ChangeExtension(fileName, ".dat");
                if (File.Exists(dataFile)) File.Delete(dataFile);
            }

            Console.Write("Введите размерность массива (целое число > 10000): ");
            string? sizeInput = Console.ReadLine()?.Trim();
            if (!long.TryParse(sizeInput, out long arraySize) || arraySize <= 10000)
            {
                Console.WriteLine("Ошибка: размерность должна быть целым числом больше 10000.");
                return;
            }

            try
            {
                vma = new VirtualMemoryArrayVarchar(fileName, arraySize, maxLength);
                currentType = $"varchar({maxLength})";
                Console.WriteLine($"Виртуальный массив varchar[{maxLength}] '{fileName}' создан и открыт.");
                Console.WriteLine($"Размерность: {vma.ArraySize} элементов.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Не удалось создать массив: {ex.Message}");
            }
        }
        static void CmdOpen(string args)
        {
            if (vma != null)
            {
                vma.Close();
                vma.Dispose();
                vma = null;
            }

            string fileName = args.Trim();
            if (string.IsNullOrEmpty(fileName))
            {
                Console.WriteLine("Укажите имя файла.");
                return;
            }

            if (!File.Exists(fileName))
            {
                Console.WriteLine($"Файл '{fileName}' не существует.");
                return;
            }

            Console.WriteLine("При открытии нужно знать тип массива.");
            Console.WriteLine("Введите тип (int, char(длина), varchar(макс_длина)): ");
            string? typeSpec = Console.ReadLine()?.Trim();

            try
            {
                if (typeSpec.StartsWith("int"))
                {
                    OpenIntArray(fileName);
                }
                else if (typeSpec.StartsWith("char"))
                {
                    OpenCharArray(fileName, typeSpec);
                }
                else if (typeSpec.StartsWith("varchar"))
                {
                    OpenVarcharArray(fileName, typeSpec);
                }
                else
                {
                    Console.WriteLine($"Неизвестный тип: {typeSpec}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Не удалось открыть файл: {ex.Message}");
            }
        }

        static void OpenIntArray(string fileName)
        {
            Console.Write("Введите размерность массива (как при создании): ");
            string? sizeInput = Console.ReadLine()?.Trim();
            if (!long.TryParse(sizeInput, out long arraySize) || arraySize <= 0)
            {
                Console.WriteLine("Некорректная размерность.");
                return;
            }

            vma = new VirtualMemoryArrayInt(fileName, arraySize);
            currentType = "int";
            Console.WriteLine($"Файл '{fileName}' открыт как массив int.");
        }

        static void OpenCharArray(string fileName, string typeSpec)
        {
            int start = typeSpec.IndexOf('(') + 1;
            int end = typeSpec.IndexOf(')');
            if (start <= 0 || end <= start)
            {
                Console.WriteLine("Неверный формат char. Используйте: char(длина)");
                return;
            }

            if (!int.TryParse(typeSpec.Substring(start, end - start), out int stringLength) || stringLength <= 0)
            {
                Console.WriteLine("Ошибка: длина строки должна быть положительным целым числом.");
                return;
            }

            Console.Write("Введите размерность массива (как при создании): ");
            string? sizeInput = Console.ReadLine()?.Trim();
            if (!long.TryParse(sizeInput, out long arraySize) || arraySize <= 0)
            {
                Console.WriteLine("Некорректная размерность.");
                return;
            }

            vma = new VirtualMemoryArrayChar(fileName, arraySize, stringLength);
            currentType = $"char({stringLength})";
            Console.WriteLine($"Файл '{fileName}' открыт как массив char[{stringLength}].");
        }

        static void OpenVarcharArray(string fileName, string typeSpec)
        {
            int start = typeSpec.IndexOf('(') + 1;
            int end = typeSpec.IndexOf(')');
            if (start <= 0 || end <= start)
            {
                Console.WriteLine("Неверный формат varchar. Используйте: varchar(макс_длина)");
                return;
            }

            if (!int.TryParse(typeSpec.Substring(start, end - start), out int maxLength) || maxLength <= 0)
            {
                Console.WriteLine("Ошибка: максимальная длина должна быть положительным целым числом.");
                return;
            }

            Console.Write("Введите размерность массива (как при создании): ");
            string? sizeInput = Console.ReadLine()?.Trim();
            if (!long.TryParse(sizeInput, out long arraySize) || arraySize <= 0)
            {
                Console.WriteLine("Некорректная размерность.");
                return;
            }

            vma = new VirtualMemoryArrayVarchar(fileName, arraySize, maxLength);
            currentType = $"varchar({maxLength})";
            Console.WriteLine($"Файл '{fileName}' открыт как массив varchar[{maxLength}].");
        }

        static void CmdInput(string args)
        {
            if (vma == null)
            {
                Console.WriteLine("Сначала откройте или создайте массив.");
                return;
            }

            args = args.Trim();
            if (!args.StartsWith("(") || !args.EndsWith(")"))
            {
                Console.WriteLine("Неверный формат. Используйте: Input (индекс, значение)");
                return;
            }

            args = args.TrimStart('(').TrimEnd(')');
            var parts = args.Split(',');
            if (parts.Length != 2)
            {
                Console.WriteLine("Неверный формат. Используйте: Input (индекс, значение)");
                return;
            }

            if (!long.TryParse(parts[0].Trim(), out long index))
            {
                Console.WriteLine("Индекс должен быть целым числом.");
                return;
            }

            string value = parts[1].Trim();

            // Убираем кавычки, если есть
            if (value.StartsWith("\"") && value.EndsWith("\""))
                value = value.Substring(1, value.Length - 2);

            try
            {
                if (vma is VirtualMemoryArrayInt intArray)
                {
                    if (!int.TryParse(value, out int intValue))
                    {
                        Console.WriteLine("Для массива int значение должно быть целым числом.");
                        return;
                    }
                    intArray[index] = intValue;
                    Console.WriteLine($"Значение {intValue} записано в элемент [{index}].");
                }
                else if (vma is VirtualMemoryArrayChar charArray)
                {
                    charArray[index] = value;
                    Console.WriteLine($"Строка \"{value}\" записана в элемент [{index}].");
                }
                else if (vma is VirtualMemoryArrayVarchar varcharArray)
                {
                    varcharArray[index] = value;
                    Console.WriteLine($"Строка \"{value}\" записана в элемент [{index}].");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка при записи: {ex.Message}");
            }
        }

        static void CmdPrint(string args)
        {
            if (vma == null)
            {
                Console.WriteLine("Сначала откройте или создайте массив.");
                return;
            }

            args = args.Trim();
            if (!args.StartsWith("(") || !args.EndsWith(")"))
            {
                Console.WriteLine("Неверный формат. Используйте: Print (индекс)");
                return;
            }

            args = args.TrimStart('(').TrimEnd(')');
            if (!long.TryParse(args, out long index))
            {
                Console.WriteLine("Индекс должен быть целым числом.");
                return;
            }

            try
            {
                if (vma is VirtualMemoryArrayInt intArray)
                {
                    int value = intArray[index];
                    Console.WriteLine($"Значение элемента [{index}] = {value}");
                }
                else if (vma is VirtualMemoryArrayChar charArray)
                {
                    string value = charArray[index];
                    Console.WriteLine($"Значение элемента [{index}] = \"{value}\"");
                }
                else if (vma is VirtualMemoryArrayVarchar varcharArray)
                {
                    string value = varcharArray[index];
                    Console.WriteLine($"Значение элемента [{index}] = \"{value}\"");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка при чтении: {ex.Message}");
            }
        }

        static void CmdHelp(string args)
        {
            string targetFile = args.Trim();
            StringBuilder helpText = new StringBuilder();
            helpText.AppendLine("Доступные команды:");
            helpText.AppendLine("  Create имя_файла(тип)            - создать новый файл");
            helpText.AppendLine("      Типы: int, char(длина), varchar(макс_длина)");
            helpText.AppendLine("      Примеры: data.bin(int), strings.bin(char(20))");
            helpText.AppendLine("  Open имя_файла                   - открыть существующий файл");
            helpText.AppendLine("  Input (индекс, значение)         - записать значение");
            helpText.AppendLine("      Для строк значение в кавычках: (0, \"Hello\")");
            helpText.AppendLine("  Print (индекс)                   - прочитать значение");
            helpText.AppendLine("  Help [имя_файла]                  - вывод справки");
            helpText.AppendLine("  Exit                               - выход из программы");
            helpText.AppendLine();
        
            if (!string.IsNullOrEmpty(targetFile))
            {
                try
                {
                    File.WriteAllText(targetFile, helpText.ToString());
                    Console.WriteLine($"Справка сохранена в файл '{targetFile}'.");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Не удалось сохранить справку: {ex.Message}");
                }
            }
            else
            {
                Console.Write(helpText.ToString());
            }
        }
    }
}
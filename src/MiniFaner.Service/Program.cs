using System.Text;
using MiniFaner.Core.Config;
using MiniFaner.Core.Diagnostics;
using MiniFaner.Core.Hosting;
using MiniFaner.Core.Localization;
using MiniFaner.Core.Setup;

namespace MiniFaner.Service;

internal static class Program
{
    internal static bool AcceptPawnIo { get; private set; }

    static int Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch
        {
        }

        foreach (string argument in args)
        {
            if (argument.Trim().Equals("--accept-pawnio", StringComparison.OrdinalIgnoreCase))
            {
                AcceptPawnIo = true;
            }
        }

        string command = FindCommand(args);
        switch (command)
        {
            case "--selfcheck":
            case "-s":
            case "selfcheck":
                return SelfCheck.Run(Console.Out);
            case "":
                return ServiceRunner.Run();
            case "--install":
            case "-i":
            case "install":
                if (!InstallArguments.TryParse(args, out InstallOptions? options, out string installCode, out string installDetail))
                {
                    Console.WriteLine("Ошибка аргументов: " + installDetail);
                    PrintInstallHelp();
                    return 13;
                }

                InstallOptions parsed = options!;
                int installed = ServiceInstaller.Install(AcceptPawnIo || parsed.AcceptPawnIo, parsed);
                if (installed != 0)
                {
                    return installed;
                }

                return ServiceInstaller.Start();
            case "--uninstall":
            case "-u":
            case "uninstall":
                return ServiceInstaller.Uninstall();
            case "--start":
            case "start":
                return ServiceInstaller.Start();
            case "--stop":
            case "stop":
                return ServiceInstaller.Stop();
            case "--status":
            case "status":
                return ServiceInstaller.Status();
            case "--verify-model":
            case "verify-model":
                return ForgetModelVerification();
            case "--stop-sync":
            case "stop-sync":
                return StopSyncMode.Run(args);
            case "--console":
            case "-c":
            case "console":
                return ConsoleMode.Run();
            case "--help":
            case "-h":
            case "/?":
            case "help":
                PrintHelp();
                return 0;
            default:
                Console.WriteLine("Неизвестная команда: " + command);
                PrintHelp();
                return 2;
        }
    }

    static string FindCommand(string[] args)
    {
        for (int index = 0; index < args.Length; index++)
        {
            string token = args[index].Trim();
            if (token.Length == 0)
            {
                continue;
            }

            if (token.Equals("--accept-pawnio", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (token.Equals("--target", StringComparison.OrdinalIgnoreCase))
            {
                index++;
                continue;
            }

            if (token.StartsWith("--target=", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return token.ToLowerInvariant();
        }

        return string.Empty;
    }

    static int ForgetModelVerification()
    {
        if (!ModelVerificationCache.Clear(AppPaths.ModelVerifyFile))
        {
            Console.WriteLine(L.T("Не удалось удалить кэш проверки модели: " + AppPaths.ModelVerifyFile, "The model check cache could not be deleted: " + AppPaths.ModelVerifyFile));
            return 1;
        }

        Console.WriteLine(L.T("Кэш проверки модели сброшен, проверка повторится при следующем запуске службы", "The model check cache is cleared, verification repeats on the next service start"));
        return 0;
    }

    static void PrintHelp()
    {
        Console.WriteLine("MiniFaner: служба управления вентилятором (FIREBAT AM02 / GMKtec M5 Plus)");
        Console.WriteLine();
        Console.WriteLine("  --install     установить, настроить и запустить службу");
        Console.WriteLine("  --target <каталог>  с --install: каталог установки, по умолчанию " + InstallTarget.Default);
        Console.WriteLine("  --accept-pawnio  с --install: установить PawnIO 2.2.0 без дополнительного запроса");
        Console.WriteLine("  --uninstall   остановить и удалить службу");
        Console.WriteLine("  --start       запустить службу");
        Console.WriteLine("  --stop        остановить службу");
        Console.WriteLine("  --status      показать состояние службы");
        Console.WriteLine("  --console     запустить управление в консоли без службы");
        Console.WriteLine("  --verify-model  сбросить кэш проверки модели, проверка повторится при следующем запуске");
        Console.WriteLine("  --stop-sync [секунды]  диагностика остановки без движка (--poll 25, --model am02|m5plus)");
        Console.WriteLine("  --selfcheck   самопроверка без оборудования, код возврата 0 при успехе");
        Console.WriteLine("  --help        эта справка");
        Console.WriteLine();
        Console.WriteLine("Данные: " + AppPaths.DataRoot);
        Console.WriteLine("Журнал: " + AppPaths.LogFile);
    }

    static void PrintInstallHelp()
    {
        Console.WriteLine("  Установка: MiniFanerSvc.exe --install --target <каталог> [--accept-pawnio]");
        Console.WriteLine("  Каталог установки должен быть доступен на запись только администраторам, по умолчанию " + InstallTarget.Default + ".");
    }
}

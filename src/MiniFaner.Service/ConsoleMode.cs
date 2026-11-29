using MiniFaner.Core.Config;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Hosting;
using MiniFaner.Core.Localization;
using MiniFaner.Core.Logging;

namespace MiniFaner.Service;

internal static class ConsoleMode
{
    internal static int Run()
    {
        try
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
        }
        catch
        {
        }

        Console.WriteLine("MiniFaner: консольный режим управления вентилятором");
        AppPaths.EnsureDirectories();
        FileLogSink file = new(AppPaths.LogFile);
        ConsoleLogSink console = new();
        EventLogSink eventLog = new();
        CompositeLog log = new(console, file, new EventLogFilterSink(eventLog));
        log.Level = LogLevel.Info;
        FanHost host = new(log);
        ManualResetEvent stop = new(false);
        ConsoleCancelEventHandler onCancel = (sender, args) =>
        {
            args.Cancel = true;
            stop.Set();
        };
        Console.CancelKeyPress += onCancel;
        try
        {
            if (!host.Start(out string error))
            {
                log.Error("консольный режим: запуск не удался: " + error);
                log.Flush();
                try
                {
                    host.Stop();
                    host.Dispose();
                }
                catch (Exception ex)
                {
                    log.Exception("консольный режим: очистка после неудачного запуска", ex);
                }

                return 1;
            }

            log.Level = LogLevel.Info;
            Console.WriteLine(L.T("консольный режим: уровень журнала из config.json игнорируется, вывод включён", "console mode: the log level from config.json is ignored, output is always on"));
            Console.WriteLine("Машина: " + host.MachineDescription);
            Console.WriteLine("Данные: " + AppPaths.DataRoot);
            Console.WriteLine("Остановка: Ctrl+C");
            Timer status = new(_ => PrintState(host), null, 1000, 2000);
            stop.WaitOne();
            status.Dispose();
            host.Stop();
            host.Dispose();
            log.Info("консольный режим: остановлен");
            log.Flush();
            return 0;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
            stop.Dispose();
            log.Dispose();
        }
    }

    static void PrintState(FanHost host)
    {
        try
        {
            FanState state = host.CurrentState;
            string temp = state.Temp >= 0 ? state.Temp + " C" : "--";
            string rpm = state.Rpm >= 0 ? state.Rpm + " об/мин" : "--";
            string duty = state.Duty >= 0 ? state.Duty + "/255" : "--";
            Console.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " " + (state.Supported ? state.ModelName : "не поддерживается") + ": " + temp + ", " + rpm + ", скорость " + duty + ", режим " + state.Mode + ", профиль «" + state.Profile + "»" + (state.Guard ? ", ЗАЩИТА" : string.Empty) + (state.Error != null ? ", ошибка " + state.Error : string.Empty));
        }
        catch (Exception ex)
        {
            Console.WriteLine("состояние не прочитано: " + ex.Message);
        }
    }
}
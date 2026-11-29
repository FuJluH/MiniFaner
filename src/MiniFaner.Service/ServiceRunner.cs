using System.Runtime.InteropServices;
using MiniFaner.Core.Config;
using MiniFaner.Core.Hosting;
using MiniFaner.Core.Logging;

namespace MiniFaner.Service;

internal static class ServiceRunner
{
    static readonly ServiceNative.ServiceMainFunction ServiceMainRoot = ServiceMain;
    static readonly ServiceNative.HandlerExFunction HandlerRoot = Handler;
    static readonly ManualResetEvent StopEvent = new(false);
    static IntPtr _statusHandle;
    static CompositeLog? _log;
    static FanHost? _host;
    static int _stopRequested;
    static uint _checkpoint;

    internal static int Run()
    {
        ServiceNative.ServiceTableEntry[] table =
        {
            new() { ServiceName = ServiceInstaller.ServiceName, ServiceProc = ServiceMainRoot },
            new() { ServiceName = null, ServiceProc = null },
        };

        if (ServiceNative.StartServiceCtrlDispatcherW(table))
        {
            return 0;
        }

        int error = Marshal.GetLastWin32Error();
        if (error == (int)ServiceNative.ErrorFailedServiceControllerConnect)
        {
            Console.WriteLine("Служба запускается диспетчером служб Windows, а не из консоли.");
            Console.WriteLine("Для запуска вручную используйте --console.");
            return 14;
        }

        Console.WriteLine("Ошибка диспетчера служб: " + error);
        return 15;
    }

    static void ServiceMain(int argc, IntPtr argv)
    {
        _statusHandle = ServiceNative.RegisterServiceCtrlHandlerExW(ServiceInstaller.ServiceName, HandlerRoot, IntPtr.Zero);
        if (_statusHandle == IntPtr.Zero)
        {
            return;
        }

        ReportStatus(ServiceNative.ServiceStartPending, 0, ServiceNative.NoError, 0, 1, 10000);
        AppPaths.EnsureDirectories();
        FileLogSink file = new(AppPaths.LogFile);
        EventLogSink eventLog = new();
        _log = new CompositeLog(file, new EventLogFilterSink(eventLog));
        _log.Level = LogLevel.Off;
        _host = new FanHost(_log);
        _host.ShutdownRequested += RequestStop;

        if (!_host.Start(out string error))
        {
            _log.Error("служба: запуск не удался: " + error);
            try
            {
                _host.Stop();
                _host.Dispose();
            }
            catch (Exception ex)
            {
                _log.Exception("служба: очистка после неудачного запуска", ex);
            }

            _log.Flush();
            _log.Dispose();
            ReportStatus(ServiceNative.ServiceStopped, 0, ServiceNative.ErrorServiceSpecificError, 1, 0, 0);
            return;
        }

        _log.Info("служба: готова, хост запущен");
        ReportStatus(ServiceNative.ServiceRunning, ServiceNative.ServiceAcceptStop | ServiceNative.ServiceAcceptShutdown | ServiceNative.ServiceAcceptSessionChange | ServiceNative.ServiceAcceptPreshutdown, ServiceNative.NoError, 0, 0, 0);

        StopEvent.WaitOne();
        ReportStatus(ServiceNative.ServiceStopPending, 0, ServiceNative.NoError, 0, ++_checkpoint, 10000);
        try
        {
            _host.Stop();
            _host.Dispose();
            _log.Info("служба: останов завершён");
        }
        catch (Exception ex)
        {
            _log.Exception("служба: ошибка останова", ex);
        }

        _log.Flush();
        _log.Dispose();
        ReportStopped();
        _statusHandle = IntPtr.Zero;
    }

    static void ReportStopped()
    {
        ServiceNative.ServiceStatus status = new()
        {
            ServiceType = ServiceNative.ServiceWin32OwnProcess,
            CurrentState = ServiceNative.ServiceStopped,
            ControlsAccepted = 0,
            Win32ExitCode = ServiceNative.NoError,
            ServiceSpecificExitCode = 0,
            CheckPoint = 0,
            WaitHint = 0,
        };
        if (_statusHandle != IntPtr.Zero)
        {
            ServiceNative.SetServiceStatus(_statusHandle, ref status);
        }
    }

    static void ReportStatus(uint state, uint accepted, uint win32, uint specific, uint checkpoint, uint waitHint)
    {
        if (_statusHandle == IntPtr.Zero)
        {
            return;
        }

        ServiceNative.ServiceStatus status = new()
        {
            ServiceType = ServiceNative.ServiceWin32OwnProcess,
            CurrentState = state,
            ControlsAccepted = accepted,
            Win32ExitCode = win32,
            ServiceSpecificExitCode = specific,
            CheckPoint = checkpoint,
            WaitHint = waitHint,
        };
        ServiceNative.SetServiceStatus(_statusHandle, ref status);
    }

    static uint Handler(uint control, uint eventType, IntPtr eventData, IntPtr context)
    {
        switch (control)
        {
            case ServiceNative.ServiceControlStop:
            case ServiceNative.ServiceControlShutdown:
            case ServiceNative.ServiceControlPreshutdown:
                RequestStop();
                return ServiceNative.NoError;
            case ServiceNative.ServiceControlSessionChange:
                if (eventType == ServiceNative.WtsSessionLogoff)
                {
                    _host?.ReleaseControl();
                }

                return ServiceNative.NoError;
            case ServiceNative.ServiceControlInterrogate:
                ReportStatus(ServiceNative.ServiceRunning, ServiceNative.ServiceAcceptStop | ServiceNative.ServiceAcceptShutdown | ServiceNative.ServiceAcceptSessionChange | ServiceNative.ServiceAcceptPreshutdown, ServiceNative.NoError, 0, 0, 0);
                return ServiceNative.NoError;
            default:
                return ServiceNative.NoError;
        }
    }

    static void RequestStop()
    {
        if (Interlocked.Exchange(ref _stopRequested, 1) != 0)
        {
            return;
        }

        ReportStatus(ServiceNative.ServiceStopPending, 0, ServiceNative.NoError, 0, ++_checkpoint, 10000);
        StopEvent.Set();
    }
}

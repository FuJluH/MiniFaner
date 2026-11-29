using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;
using MiniFaner.Core.Config;
using MiniFaner.Core.Hardware;
using MiniFaner.Core.Native;
using MiniFaner.Core.Security;
using MiniFaner.Core.Setup;

namespace MiniFaner.Service;

internal static class ServiceInstaller
{
    internal const string ServiceName = "MiniFanerSvc";
    internal const string DisplayName = "MiniFaner Fan Control";
    internal const string Description = "Служба управления вентилятором ноутбуков FIREBAT AM02 и GMKtec M5 Plus через EC IT5570E";
    const string EventLogKeyPath = @"SYSTEM\CurrentControlSet\Services\EventLog\Application\MiniFaner";
    const string EventSourceName = "MiniFaner";

    internal static int Install(bool acceptPawnIo, InstallOptions options)
    {
        try
        {
            string source = TrimDirectory(AppContext.BaseDirectory);
            string target = options.Target;
            if (!PrepareTarget(target, out string targetError))
            {
                Console.WriteLine("Ошибка: " + targetError);
                return 6;
            }

            if (!ValidatePayload(source, out string payloadError))
            {
                Console.WriteLine("Ошибка: " + payloadError);
                return 2;
            }

            bool pawnIoPresent = PawnIoPresent(out string pawnError);
            if (!pawnIoPresent && !acceptPawnIo)
            {
                if (Console.IsInputRedirected)
                {
                    Console.WriteLine("Ошибка: PawnIO 2.2.0 не установлен. Ввод перенаправлен, поэтому запрос на установку драйвера не задан. Повторите установку с флагом --accept-pawnio, если согласны установить PawnIO 2.2.0.");
                    return 7;
                }

                if (!AskPawnIoConsent())
                {
                    Console.WriteLine("Установка отменена: PawnIO 2.2.0 не будет установлен. Драйвер PawnIO нужен службе для доступа к контроллеру вентилятора.");
                    return 7;
                }
            }

            if (!StopBeforeReplace(out string stopError))
            {
                Console.WriteLine("Ошибка: " + stopError);
                return 11;
            }

            if (!CopyPayload(source, target, out string copyError))
            {
                Console.WriteLine("Ошибка: " + copyError);
                return 2;
            }

            if (!pawnIoPresent)
            {
                Console.WriteLine("Внимание: PawnIO не установлен (" + pawnError + "). Устанавливаю драйвер PawnIO 2.2.0.");
                ConsoleLogSink pawnLog = new();
                if (PawnIoInstaller.TryEnsureInstalled(pawnLog, out string pawnInstallError))
                {
                    Console.WriteLine("PawnIO установлен и доступен.");
                }
                else if (pawnInstallError.Contains(PawnIoInstaller.RebootRequiredHint, StringComparison.Ordinal))
                {
                    Console.WriteLine("Внимание: " + pawnInstallError + ". Служба установится, управление станет доступно после перезагрузки.");
                }
                else
                {
                    Console.WriteLine("Внимание: PawnIO не установлен: " + pawnInstallError + ". Служба установится, но управление будет недоступно.");
                }
            }

            string binary = Path.Combine(target, InstallTarget.ServiceExecutableName);
            IntPtr manager = ServiceNative.OpenSCManagerW(null, null, ServiceNative.ScManagerAllAccess);
            if (manager == IntPtr.Zero)
            {
                Console.WriteLine("Ошибка: нет доступа к диспетчеру служб. Запустите установку от администратора.");
                return 3;
            }

            IntPtr dependencies = BuildDependencies();
            IntPtr service = ServiceNative.OpenServiceW(manager, ServiceName, ServiceNative.ServiceAllAccess);
            string quoted = "\"" + binary + "\"";
            if (service == IntPtr.Zero)
            {
                service = ServiceNative.CreateServiceW(manager, ServiceName, DisplayName, ServiceNative.ServiceAllAccess, ServiceNative.ServiceWin32OwnProcess, ServiceNative.ServiceAutoStart, ServiceNative.ServiceErrorNormal, quoted, null, IntPtr.Zero, dependencies, IntPtr.Zero, IntPtr.Zero);
                if (service == IntPtr.Zero)
                {
                    int error = Marshal.GetLastWin32Error();
                    Console.WriteLine("Ошибка: служба не создана, код " + error + ": " + new System.ComponentModel.Win32Exception(error).Message);
                    Free(dependencies);
                    ServiceNative.CloseServiceHandle(manager);
                    return 4;
                }

                Console.WriteLine("Служба создана: " + ServiceName + ", файл " + binary);
            }
            else
            {
                bool changed = ServiceNative.ChangeServiceConfigW(service, ServiceNative.ServiceWin32OwnProcess, ServiceNative.ServiceAutoStart, ServiceNative.ServiceErrorNormal, quoted, null, IntPtr.Zero, dependencies, IntPtr.Zero, IntPtr.Zero, DisplayName);
                Console.WriteLine(changed ? "Служба уже была установлена, настройки обновлены, файл " + binary : "Служба уже была установлена, настройки не изменены, файл " + binary);
            }

            int pawnState = Configure(service);
            Free(dependencies);
            RegisterEventSource(binary);
            ServiceNative.CloseServiceHandle(service);
            ServiceNative.CloseServiceHandle(manager);
            EnsureSharedDataAccess(target);
            Console.WriteLine("Файлы программы: " + target);
            Console.WriteLine(pawnState == 0 ? "Готово. Запуск: MiniFanerSvc.exe --start" : "Готово с предупреждениями.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("Ошибка установки: " + ex.Message);
            return 5;
        }
    }

    static string TrimDirectory(string path)
    {
        string full = Path.GetFullPath(path);
        string root = Path.GetPathRoot(full) ?? string.Empty;
        return full.Length > root.Length ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : full;
    }

    static bool PrepareTarget(string target, out string error)
    {
        error = string.Empty;
        string? existing = target;
        while (!string.IsNullOrEmpty(existing) && !Directory.Exists(existing))
        {
            existing = Path.GetDirectoryName(existing);
        }

        if (string.IsNullOrEmpty(existing))
        {
            error = "каталог " + target + " не найден и не может быть создан.";
            return false;
        }

        if (!DirectoryTrust.Check(existing, out string ancestorCode, out string ancestorDetail))
        {
            error = "каталог " + existing + " доступен на запись не администраторам (" + DescribeTrust(ancestorCode) + ", " + ancestorDetail + "). Службу нельзя ставить в папку, которую может изменить обычный пользователь.";
            return false;
        }

        try
        {
            Directory.CreateDirectory(target);
        }
        catch (Exception ex)
        {
            error = "каталог " + target + " не создан: " + ex.Message;
            return false;
        }

        if (!DirectoryTrust.Check(target, out string targetCode, out string targetDetail))
        {
            error = "каталог " + target + " не подходит (" + DescribeTrust(targetCode) + ", " + targetDetail + ").";
            return false;
        }

        return true;
    }

    static string DescribeTrust(string code)
    {
        switch (code)
        {
            case DirectoryTrust.FailureOwner:
                return "владелец не администратор, SYSTEM или TrustedInstaller";
            case DirectoryTrust.FailureWrite:
                return "запись разрешена обычным пользователям";
            case DirectoryTrust.FailureReparse:
                return "каталог является точкой монтирования";
            case DirectoryTrust.FailureEmpty:
                return "пустой путь";
            default:
                return "каталог не проверен";
        }
    }

    static bool ValidatePayload(string source, out string error)
    {
        error = string.Empty;
        string service = Path.Combine(source, InstallTarget.ServiceExecutableName);
        if (!File.Exists(service))
        {
            error = "не найден " + service + ". Распакуйте поставку целиком и повторите установку.";
            return false;
        }

        string app = Path.Combine(source, InstallTarget.AppExecutableName);
        if (!File.Exists(app))
        {
            error = "не найден " + app + ". Распакуйте поставку целиком и повторите установку.";
            return false;
        }

        string module = Path.Combine(source, InstallTarget.ModuleFolderName, InstallTarget.ModuleFileName);
        if (File.Exists(module) && !ModuleLocator.Verify(module, out string moduleError))
        {
            error = moduleError;
            return false;
        }

        return true;
    }

    static bool StopBeforeReplace(out string error)
    {
        error = string.Empty;
        IntPtr manager = ServiceNative.OpenSCManagerW(null, null, ServiceNative.ScManagerAllAccess);
        if (manager == IntPtr.Zero)
        {
            error = "нет доступа к диспетчеру служб.";
            return false;
        }

        try
        {
            IntPtr service = ServiceNative.OpenServiceW(manager, ServiceName, ServiceNative.ServiceAllAccess);
            if (service == IntPtr.Zero)
            {
                return true;
            }

            try
            {
                ServiceNative.ServiceStatus status = default;
                if (!ServiceNative.QueryServiceStatus(service, ref status) || status.CurrentState == ServiceNative.ServiceStopped)
                {
                    return true;
                }

                if (!ServiceNative.ControlService(service, ServiceNative.ServiceControlStop, ref status) && status.CurrentState != ServiceNative.ServiceStopped)
                {
                    error = "служба не остановилась, код " + Marshal.GetLastWin32Error() + ".";
                    return false;
                }

                if (!WaitStopped(service, 15000))
                {
                    error = "служба не остановилась за 15 с.";
                    return false;
                }

                Console.WriteLine("Служба остановлена перед заменой файлов.");
                return true;
            }
            finally
            {
                ServiceNative.CloseServiceHandle(service);
            }
        }
        finally
        {
            ServiceNative.CloseServiceHandle(manager);
        }
    }

    static bool CopyPayload(string source, string target, out string error)
    {
        error = string.Empty;
        if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            CopyFile(Path.Combine(source, InstallTarget.ServiceExecutableName), Path.Combine(target, InstallTarget.ServiceExecutableName));
            CopyFile(Path.Combine(source, InstallTarget.AppExecutableName), Path.Combine(target, InstallTarget.AppExecutableName));

            string sourceModule = Path.Combine(source, InstallTarget.ModuleFolderName, InstallTarget.ModuleFileName);
            if (File.Exists(sourceModule))
            {
                string moduleDirectory = Path.Combine(target, InstallTarget.ModuleFolderName);
                Directory.CreateDirectory(moduleDirectory);
                CopyFile(sourceModule, Path.Combine(moduleDirectory, InstallTarget.ModuleFileName));
            }
            else
            {
                Console.WriteLine("Внимание: " + sourceModule + " не найден, модуль не скопирован.");
            }

            string sourceReadme = Path.Combine(source, InstallTarget.ReadmeFileName);
            if (File.Exists(sourceReadme))
            {
                CopyFile(sourceReadme, Path.Combine(target, InstallTarget.ReadmeFileName));
            }

            string sourceDocs = Path.Combine(source, InstallTarget.DocsFolderName);
            if (Directory.Exists(sourceDocs))
            {
                CopyDirectory(sourceDocs, Path.Combine(target, InstallTarget.DocsFolderName));
            }

            return true;
        }
        catch (Exception ex)
        {
            error = "файлы не скопированы в " + target + ": " + ex.Message;
            return false;
        }
    }

    static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination) ?? target);
            CopyFile(file, destination);
        }
    }

    static void CopyFile(string source, string target)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                File.Copy(source, target, true);
                return;
            }
            catch (IOException) when (attempt < 2)
            {
                Thread.Sleep(200);
            }
        }
    }

    static void EnsureSharedDataAccess(string target)
    {
        if (!AppPaths.IsProtectedPath(target))
        {
            return;
        }

        string dataRoot = InstallTarget.SharedDataRoot;
        try
        {
            Directory.CreateDirectory(dataRoot);
            DirectoryInfo info = new(dataRoot);
            DirectorySecurity security = info.GetAccessControl();
            SecurityIdentifier users = new(WellKnownSidType.BuiltinUsersSid, null);
            security.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.Modify, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            info.SetAccessControl(security);
            Console.WriteLine("Данные: " + dataRoot + " (запись разрешена пользователям)");
        }
        catch (Exception ex)
        {
            Console.WriteLine("Внимание: не удалось выдать пользователям запись в " + dataRoot + ": " + ex.Message);
        }
    }

    internal static int Uninstall()
    {
        try
        {
            IntPtr manager = ServiceNative.OpenSCManagerW(null, null, ServiceNative.ScManagerAllAccess);
            if (manager == IntPtr.Zero)
            {
                Console.WriteLine("Ошибка: нет доступа к диспетчеру служб. Запустите от администратора.");
                return 3;
            }

            IntPtr service = ServiceNative.OpenServiceW(manager, ServiceName, ServiceNative.ServiceAllAccess);
            if (service == IntPtr.Zero)
            {
                Console.WriteLine("Служба не установлена.");
                UnregisterEventSource();
                ServiceNative.CloseServiceHandle(manager);
                return 0;
            }

            ServiceNative.ServiceStatus status = default;
            if (ServiceNative.QueryServiceStatus(service, ref status) && status.CurrentState != ServiceNative.ServiceStopped)
            {
                ServiceNative.ControlService(service, ServiceNative.ServiceControlStop, ref status);
                WaitStopped(service, 15000);
            }

            bool deleted = ServiceNative.DeleteService(service);
            int error = Marshal.GetLastWin32Error();
            ServiceNative.CloseServiceHandle(service);
            ServiceNative.CloseServiceHandle(manager);
            UnregisterEventSource();
            if (deleted || error == 1072)
            {
                Console.WriteLine("Служба удалена.");
                return 0;
            }

            Console.WriteLine("Ошибка удаления, код " + error);
            return 6;
        }
        catch (Exception ex)
        {
            Console.WriteLine("Ошибка удаления: " + ex.Message);
            return 5;
        }
    }

    internal static int Start()
    {
        IntPtr manager = ServiceNative.OpenSCManagerW(null, null, ServiceNative.ScManagerConnect);
        if (manager == IntPtr.Zero)
        {
            Console.WriteLine("Ошибка: нет доступа к диспетчеру служб.");
            return 3;
        }

        IntPtr service = ServiceNative.OpenServiceW(manager, ServiceName, ServiceNative.ServiceQueryStatus | ServiceNative.ServiceStart | ServiceNative.ServiceStop);
        if (service == IntPtr.Zero)
        {
            Console.WriteLine("Служба не установлена. Сначала выполните --install.");
            ServiceNative.CloseServiceHandle(manager);
            return 7;
        }

        ServiceNative.ServiceStatus status = default;
        ServiceNative.QueryServiceStatus(service, ref status);
        if (status.CurrentState == ServiceNative.ServiceRunning)
        {
            Console.WriteLine("Служба уже работает.");
            ServiceNative.CloseServiceHandle(service);
            ServiceNative.CloseServiceHandle(manager);
            return 0;
        }

        bool started = ServiceNative.StartServiceW(service, 0, IntPtr.Zero);
        int error = Marshal.GetLastWin32Error();
        if (!started && error != 1056)
        {
            Console.WriteLine("Ошибка запуска, код " + error + ": " + new System.ComponentModel.Win32Exception(error).Message);
            ServiceNative.CloseServiceHandle(service);
            ServiceNative.CloseServiceHandle(manager);
            return 8;
        }

        for (int i = 0; i < 150; i++)
        {
            Thread.Sleep(100);
            if (!ServiceNative.QueryServiceStatus(service, ref status))
            {
                continue;
            }

            if (status.CurrentState == ServiceNative.ServiceRunning)
            {
                Console.WriteLine("Служба запущена.");
                ServiceNative.CloseServiceHandle(service);
                ServiceNative.CloseServiceHandle(manager);
                return 0;
            }

            if (status.CurrentState == ServiceNative.ServiceStopped)
            {
                Console.WriteLine("Служба остановилась при запуске, код " + status.Win32ExitCode + "/" + status.ServiceSpecificExitCode + ". Журнал: " + AppPaths.LogFile);
                ServiceNative.CloseServiceHandle(service);
                ServiceNative.CloseServiceHandle(manager);
                return 9;
            }
        }

        Console.WriteLine("Служба не перешла в рабочее состояние за 15 с. Журнал: " + AppPaths.LogFile);
        ServiceNative.CloseServiceHandle(service);
        ServiceNative.CloseServiceHandle(manager);
        return 10;
    }

    internal static int Stop()
    {
        IntPtr manager = ServiceNative.OpenSCManagerW(null, null, ServiceNative.ScManagerConnect);
        if (manager == IntPtr.Zero)
        {
            Console.WriteLine("Ошибка: нет доступа к диспетчеру служб.");
            return 3;
        }

        IntPtr service = ServiceNative.OpenServiceW(manager, ServiceName, ServiceNative.ServiceQueryStatus | ServiceNative.ServiceStop);
        if (service == IntPtr.Zero)
        {
            Console.WriteLine("Служба не установлена.");
            ServiceNative.CloseServiceHandle(manager);
            return 7;
        }

        ServiceNative.ServiceStatus status = default;
        ServiceNative.QueryServiceStatus(service, ref status);
        if (status.CurrentState == ServiceNative.ServiceStopped)
        {
            Console.WriteLine("Служба уже остановлена.");
            ServiceNative.CloseServiceHandle(service);
            ServiceNative.CloseServiceHandle(manager);
            return 0;
        }

        bool stopped = ServiceNative.ControlService(service, ServiceNative.ServiceControlStop, ref status);
        if (!stopped)
        {
            int error = Marshal.GetLastWin32Error();
            Console.WriteLine("Ошибка остановки, код " + error);
            ServiceNative.CloseServiceHandle(service);
            ServiceNative.CloseServiceHandle(manager);
            return 11;
        }

        bool ok = WaitStopped(service, 15000);
        ServiceNative.CloseServiceHandle(service);
        ServiceNative.CloseServiceHandle(manager);
        Console.WriteLine(ok ? "Служба остановлена." : "Служба не остановилась за 15 с.");
        return ok ? 0 : 12;
    }

    internal static int Status()
    {
        IntPtr manager = ServiceNative.OpenSCManagerW(null, null, ServiceNative.ScManagerConnect);
        if (manager == IntPtr.Zero)
        {
            Console.WriteLine("Нет доступа к диспетчеру служб.");
            return 3;
        }

        IntPtr service = ServiceNative.OpenServiceW(manager, ServiceName, ServiceNative.ServiceQueryStatus);
        if (service == IntPtr.Zero)
        {
            Console.WriteLine("Служба " + ServiceName + " не установлена.");
            ServiceNative.CloseServiceHandle(manager);
            return 0;
        }

        ServiceNative.ServiceStatus status = default;
        bool ok = ServiceNative.QueryServiceStatus(service, ref status);
        ServiceNative.CloseServiceHandle(service);
        ServiceNative.CloseServiceHandle(manager);
        if (!ok)
        {
            Console.WriteLine("Состояние не прочитано.");
            return 13;
        }

        Console.WriteLine("Служба: " + ServiceName);
        Console.WriteLine("Состояние: " + StateText(status.CurrentState));
        Console.WriteLine("Код выхода: " + status.Win32ExitCode + " / " + status.ServiceSpecificExitCode);
        Console.WriteLine("Журнал: " + AppPaths.LogFile);
        if (File.Exists(AppPaths.LogFile))
        {
            Console.WriteLine("Размер журнала: " + new FileInfo(AppPaths.LogFile).Length + " байт");
        }

        return 0;
    }

    static int Configure(IntPtr service)
    {
        int warnings = 0;
        ServiceNative.ServiceDescription description = new()
        {
            Description = Marshal.StringToHGlobalUni(Description),
        };
        IntPtr descriptionPtr = Marshal.AllocHGlobal(Marshal.SizeOf<ServiceNative.ServiceDescription>());
        try
        {
            Marshal.StructureToPtr(description, descriptionPtr, false);
            if (!ServiceNative.ChangeServiceConfig2W(service, ServiceNative.ServiceConfigDescription, descriptionPtr))
            {
                warnings++;
                Console.WriteLine("Внимание: описание службы не применено, код " + Marshal.GetLastWin32Error() + ".");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(descriptionPtr);
            Marshal.FreeHGlobal(description.Description);
        }

        ServiceNative.ServiceDelayedAutoStartInfo delayed = new() { DelayedAutoStart = true };
        IntPtr delayedPtr = Marshal.AllocHGlobal(Marshal.SizeOf<ServiceNative.ServiceDelayedAutoStartInfo>());
        try
        {
            Marshal.StructureToPtr(delayed, delayedPtr, false);
            if (!ServiceNative.ChangeServiceConfig2W(service, ServiceNative.ServiceConfigDelayedAutoStart, delayedPtr))
            {
                warnings++;
                Console.WriteLine("Внимание: отложенный автозапуск не применён, код " + Marshal.GetLastWin32Error() + ".");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(delayedPtr);
        }

        ServiceNative.ServicePreshutdownInfo preshutdown = new() { PreshutdownTimeout = 5000 };
        IntPtr preshutdownPtr = Marshal.AllocHGlobal(Marshal.SizeOf<ServiceNative.ServicePreshutdownInfo>());
        try
        {
            Marshal.StructureToPtr(preshutdown, preshutdownPtr, false);
            if (!ServiceNative.ChangeServiceConfig2W(service, ServiceNative.ServiceConfigPreshutdown, preshutdownPtr))
            {
                int preshutdownError = Marshal.GetLastWin32Error();
                if (preshutdownError == 87)
                {
                    Console.WriteLine("Информация: служба не принимает уведомление о завершении работы (код 87), это не ошибка.");
                }
                else
                {
                    warnings++;
                    Console.WriteLine("Внимание: обработка завершения работы не применена, код " + preshutdownError + ".");
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(preshutdownPtr);
        }

        ServiceNative.ScAction[] actions =
        {
            new() { Type = ServiceNative.ScActionRestart, Delay = 5000 },
            new() { Type = ServiceNative.ScActionRestart, Delay = 10000 },
            new() { Type = ServiceNative.ScActionRestart, Delay = 30000 },
        };
        int actionSize = Marshal.SizeOf<ServiceNative.ScAction>();
        IntPtr actionsPtr = Marshal.AllocHGlobal(actionSize * actions.Length);
        IntPtr failurePtr = Marshal.AllocHGlobal(Marshal.SizeOf<ServiceNative.ServiceFailureActions>());
        try
        {
            for (int i = 0; i < actions.Length; i++)
            {
                Marshal.StructureToPtr(actions[i], actionsPtr + i * actionSize, false);
            }

            ServiceNative.ServiceFailureActions failure = new()
            {
                ResetPeriod = 86400,
                RebootMessage = IntPtr.Zero,
                Command = IntPtr.Zero,
                ActionsCount = (uint)actions.Length,
                Actions = actionsPtr,
            };
            Marshal.StructureToPtr(failure, failurePtr, false);
            if (!ServiceNative.ChangeServiceConfig2W(service, ServiceNative.ServiceConfigFailureActions, failurePtr))
            {
                warnings++;
                Console.WriteLine("Внимание: действия при сбое не применены, код " + Marshal.GetLastWin32Error() + ".");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(failurePtr);
            Marshal.FreeHGlobal(actionsPtr);
        }

        ServiceNative.ServiceFailureActionsFlag actionsFlag = new() { FailureActionsOnNonCrashFailures = true };
        IntPtr flagPtr = Marshal.AllocHGlobal(Marshal.SizeOf<ServiceNative.ServiceFailureActionsFlag>());
        try
        {
            Marshal.StructureToPtr(actionsFlag, flagPtr, false);
            if (!ServiceNative.ChangeServiceConfig2W(service, ServiceNative.ServiceConfigFailureActionsFlag, flagPtr))
            {
                warnings++;
                Console.WriteLine("Внимание: учёт остановок как сбоев не применён, код " + Marshal.GetLastWin32Error() + ".");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(flagPtr);
        }

        return warnings;
    }

    static string StateText(uint state)
    {
        switch (state)
        {
            case ServiceNative.ServiceStopped:
                return "остановлена";
            case ServiceNative.ServiceStartPending:
                return "запускается";
            case ServiceNative.ServiceStopPending:
                return "останавливается";
            case ServiceNative.ServiceRunning:
                return "работает";
            default:
                return "состояние " + state;
        }
    }

    static bool WaitStopped(IntPtr service, int timeoutMs)
    {
        for (int elapsed = 0; elapsed < timeoutMs; elapsed += 100)
        {
            ServiceNative.ServiceStatus status = default;
            if (ServiceNative.QueryServiceStatus(service, ref status) && status.CurrentState == ServiceNative.ServiceStopped)
            {
                return true;
            }

            Thread.Sleep(100);
        }

        return false;
    }

    static IntPtr BuildDependencies()
    {
        List<string> names = new();
        if (ServiceExists("PawnIO"))
        {
            names.Add("PawnIO");
        }

        if (ServiceExists("PlugPlay"))
        {
            names.Add("PlugPlay");
        }

        if (names.Count == 0)
        {
            return IntPtr.Zero;
        }

        string joined = string.Join("\0", names) + "\0\0";
        return Marshal.StringToHGlobalUni(joined);
    }

    static bool ServiceExists(string name)
    {
        IntPtr manager = ServiceNative.OpenSCManagerW(null, null, ServiceNative.ScManagerConnect);
        if (manager == IntPtr.Zero)
        {
            return false;
        }

        IntPtr service = ServiceNative.OpenServiceW(manager, name, ServiceNative.ServiceQueryStatus);
        if (service != IntPtr.Zero)
        {
            ServiceNative.CloseServiceHandle(service);
        }

        ServiceNative.CloseServiceHandle(manager);
        return service != IntPtr.Zero;
    }

    static bool AskPawnIoConsent()
    {
        Console.WriteLine("PawnIO 2.2.0 не найден: службе MiniFaner нужен драйвер PawnIO для доступа к контроллеру вентилятора.");
        Console.WriteLine("Источник: официальный установщик проекта PawnIO (namazso), страница https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe");
        Console.WriteLine("SHA-256: " + PawnIoInstaller.ExpectedSha256);
        Console.Write("Установить PawnIO 2.2.0 и продолжить установку службы? [д/н, Enter — нет]: ");
        string? answer;
        try
        {
            answer = Console.ReadLine();
        }
        catch
        {
            return false;
        }

        return IsAffirmative(answer);
    }

    static bool IsAffirmative(string? answer)
    {
        if (string.IsNullOrWhiteSpace(answer))
        {
            return false;
        }

        string value = answer.Trim().ToLowerInvariant();
        return value == "y" || value == "yes" || value == "д" || value == "да";
    }

    static bool PawnIoPresent(out string error)
    {
        if (PawnIoInstaller.IsAvailable())
        {
            error = string.Empty;
            return true;
        }

        error = string.IsNullOrEmpty(PawnIoInstaller.LastError) ? "устройство PawnIO не открылось" : PawnIoInstaller.LastError;
        return false;
    }

    static void RegisterEventSource(string binary)
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.CreateSubKey(EventLogKeyPath);
            if (key == null)
            {
                return;
            }

            key.SetValue("EventMessageFile", binary, RegistryValueKind.ExpandString);
            key.SetValue("TypesSupported", 7, RegistryValueKind.DWord);
        }
        catch (Exception ex)
        {
            Console.WriteLine("Внимание: источник журнала не зарегистрирован: " + ex.Message);
        }
    }

    static void UnregisterEventSource()
    {
        try
        {
            Registry.LocalMachine.DeleteSubKeyTree(EventLogKeyPath, false);
        }
        catch
        {
        }
    }

    static void Free(IntPtr pointer)
    {
        if (pointer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(pointer);
        }
    }
}

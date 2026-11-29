using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using MiniFaner.Core.Config;
using MiniFaner.Core.Logging;

namespace MiniFaner.Core.Native;

public static class PawnIoInstaller
{
    public const string DownloadUrl = "https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe";
    public const string InstallerFileName = "PawnIO_setup.exe";
    public const long ExpectedLength = 3410960L;
    public const string ExpectedSha256 = "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";
    public const string RebootRequiredHint = "возможно, требуется перезагрузка";

    const int ErrorAccessDenied = 5;
    const int ErrorFileNotFound = 2;
    const int ErrorPathNotFound = 3;
    const long MaximumDownloadBytes = 10L * 1024L * 1024L;
    const int DownloadTimeoutMinutes = 5;
    const int InstallTimeoutMilliseconds = 180000;
    const int ProbeAttempts = 10;
    const int ProbeDelayMilliseconds = 500;
    const int CopyBufferBytes = 81920;
    const string DevicePath = @"\\.\PawnIO";
    const string GlobalDevicePath = @"\\?\GLOBALROOT\Device\PawnIO";
    const FileSystemRights WriteRights = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteExtendedAttributes | FileSystemRights.WriteAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

    public static string LastError { get; private set; } = string.Empty;

    public static bool IsAvailable()
    {
        LastError = string.Empty;
        if (Probe(DevicePath, out string firstError))
        {
            return true;
        }

        if (Probe(GlobalDevicePath, out string secondError))
        {
            return true;
        }

        LastError = firstError + "; " + secondError;
        return false;
    }

    public static bool TryEnsureInstalled(ILogSink? log, out string error, CancellationToken cancellationToken = default)
    {
        error = string.Empty;
        try
        {
            return EnsureCore(log, out error, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            error = "установка PawnIO отменена";
            log?.Error(error);
            return false;
        }
        catch (Exception ex)
        {
            error = "непредвиденная ошибка установки PawnIO: " + ex.GetType().Name + ": " + ex.Message;
            log?.Error(error);
            return false;
        }
    }

    static bool EnsureCore(ILogSink? log, out string error, CancellationToken cancellationToken)
    {
        error = string.Empty;
        if (IsAvailable())
        {
            log?.Debug("PawnIO доступен");
            return true;
        }

        string probeError = LastError;
        if (!IsElevated())
        {
            error = "для установки PawnIO требуются права администратора, устройство недоступно (" + probeError + ")";
            log?.Error(error);
            return false;
        }

        log?.Info("PawnIO не обнаружен, начинаю установку");

        StagingDirectory? staging = null;
        FileStream? staged = null;
        try
        {
            staging = CreateStagingDirectory(log, out string stagingError);
            if (staging == null)
            {
                error = stagingError;
                log?.Error(error);
                return false;
            }

            string stagedPath = Path.Combine(staging.DirectoryPath, InstallerFileName);
            if (TryStageLocalInstaller(stagedPath, log, cancellationToken, out staged, out string localRejection))
            {
                log?.Info("использую локальный установщик PawnIO: " + stagedPath);
            }
            else
            {
                if (!string.IsNullOrEmpty(localRejection))
                {
                    log?.Info("локальный установщик PawnIO отклонён: " + localRejection);
                }

                if (!DownloadInstaller(stagedPath, log, cancellationToken, out staged, out string downloadError))
                {
                    error = "не удалось скачать установщик PawnIO: " + downloadError;
                    if (!string.IsNullOrEmpty(localRejection))
                    {
                        error += "; локальный установщик отклонён: " + localRejection;
                    }

                    log?.Error(error);
                    return false;
                }
            }

            if (!RunInstaller(stagedPath, log, cancellationToken, out string runError))
            {
                error = runError;
                log?.Error(error);
                return false;
            }

            WaitForDevice(cancellationToken);
            if (IsAvailable())
            {
                log?.Info("PawnIO установлен и доступен");
                return true;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                error = "установка PawnIO отменена после запуска установщика";
                log?.Error(error);
                return false;
            }

            error = "PawnIO установлен, но устройство пока недоступно; " + RebootRequiredHint + (string.IsNullOrEmpty(LastError) ? string.Empty : " (" + LastError + ")");
            log?.Error(error);
            return false;
        }
        finally
        {
            if (staged != null)
            {
                staged.Dispose();
                staged = null;
            }

            staging?.Dispose();
        }
    }

    static bool Probe(string path, out string error)
    {
        error = string.Empty;
        using SafeFileHandle handle = NativeMethods.CreateFileW(path, NativeMethods.GenericRead | NativeMethods.GenericWrite, NativeMethods.FileShareRead | NativeMethods.FileShareWrite, IntPtr.Zero, NativeMethods.OpenExisting, 0, IntPtr.Zero);
        if (!handle.IsInvalid)
        {
            return true;
        }

        int code = Marshal.GetLastWin32Error();
        if (code == ErrorAccessDenied)
        {
            return true;
        }

        if (code == ErrorFileNotFound || code == ErrorPathNotFound)
        {
            error = path + ": устройство не найдено, " + Describe(code);
            return false;
        }

        error = path + ": не удалось открыть устройство, " + Describe(code);
        return false;
    }

    static string Describe(int code)
    {
        return "код " + code + " (" + new Win32Exception(code).Message + ")";
    }

    static StagingDirectory? CreateStagingDirectory(ILogSink? log, out string error)
    {
        error = string.Empty;
        List<string> roots = new();
        string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (!string.IsNullOrWhiteSpace(programData))
        {
            roots.Add(Path.Combine(programData, "MiniFaner"));
        }

        string temporary = Path.GetTempPath();
        if (!string.IsNullOrWhiteSpace(temporary))
        {
            roots.Add(Path.Combine(temporary, "MiniFaner"));
        }

        foreach (string root in roots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            try
            {
                if (File.Exists(root))
                {
                    error = root + ": путь занят файлом";
                    continue;
                }

                Directory.CreateDirectory(root);
                if (IsReparsePoint(root))
                {
                    error = root + ": каталог является точкой повторной обработки";
                    log?.Info("каталог размещения установщика отклонён: " + error);
                    continue;
                }

                string path = Path.Combine(root, "staging-" + Guid.NewGuid().ToString("N"));
                if (!CreateProtectedDirectory(path, out string createError))
                {
                    error = createError;
                    continue;
                }

                if (IsReparsePoint(path) || !HasProtectedAcl(path))
                {
                    DeleteDirectory(path);
                    error = path + ": каталог не прошёл проверку защиты";
                    log?.Info("каталог размещения установщика отклонён: " + error);
                    continue;
                }

                return new StagingDirectory(path);
            }
            catch (Exception ex)
            {
                error = root + ": " + ex.GetType().Name + ": " + ex.Message;
            }
        }

        if (string.IsNullOrEmpty(error))
        {
            error = "не удалось создать защищённый каталог для установщика PawnIO";
        }

        return null;
    }

    static bool CreateProtectedDirectory(string path, out string error)
    {
        error = string.Empty;
        try
        {
            SecurityIdentifier system = new(WellKnownSidType.LocalSystemSid, null);
            SecurityIdentifier administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
            DirectorySecurity security = new();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(administrators, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(path).Create(security);
            return true;
        }
        catch (Exception ex)
        {
            error = path + ": " + ex.GetType().Name + ": " + ex.Message;
            return false;
        }
    }

    static bool HasProtectedAcl(string path)
    {
        try
        {
            DirectorySecurity security = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access);
            if (!security.AreAccessRulesProtected)
            {
                return false;
            }

            foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                if (rule.AccessControlType != AccessControlType.Allow || rule.IdentityReference is not SecurityIdentifier sid)
                {
                    continue;
                }

                if (sid.IsWellKnown(WellKnownSidType.LocalSystemSid) || sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid))
                {
                    continue;
                }

                if ((rule.FileSystemRights & WriteRights) != 0)
                {
                    return false;
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    static bool TryStageLocalInstaller(string stagedPath, ILogSink? log, CancellationToken cancellationToken, out FileStream? staged, out string rejection)
    {
        staged = null;
        rejection = string.Empty;
        foreach (string candidate in LocalInstallerCandidates())
        {
            if (!File.Exists(candidate))
            {
                continue;
            }

            if (IsReparsePoint(candidate))
            {
                rejection = candidate + ": путь является точкой повторной обработки";
                log?.Info("локальный установщик PawnIO отклонён: " + rejection);
                continue;
            }

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                using FileStream source = new(candidate, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferBytes, FileOptions.SequentialScan);
                if (source.Length != ExpectedLength)
                {
                    rejection = candidate + ": размер " + source.Length + " байт, ожидается " + ExpectedLength;
                    log?.Info("локальный установщик PawnIO отклонён: " + rejection);
                    continue;
                }

                string sourceHash = ComputeSha256(source);
                if (!string.Equals(sourceHash, ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    rejection = candidate + ": SHA-256 " + sourceHash + " не совпадает с ожидаемой " + ExpectedSha256;
                    log?.Info("локальный установщик PawnIO отклонён: " + rejection);
                    continue;
                }

                source.Position = 0;
                using (FileStream target = new(stagedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, CopyBufferBytes, FileOptions.SequentialScan))
                {
                    CopyStream(source, target, cancellationToken);
                }

                FileStream verified = new(stagedPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (!VerifyInstallerHandle(verified, stagedPath, out string verifyError))
                {
                    verified.Dispose();
                    DeleteFile(stagedPath);
                    rejection = candidate + ": " + verifyError;
                    log?.Info("локальный установщик PawnIO отклонён: " + rejection);
                    continue;
                }

                staged = verified;
                return true;
            }
            catch (OperationCanceledException)
            {
                DeleteFile(stagedPath);
                throw;
            }
            catch (Exception ex)
            {
                DeleteFile(stagedPath);
                rejection = candidate + ": " + ex.GetType().Name + ": " + ex.Message;
                log?.Info("локальный установщик PawnIO отклонён: " + rejection);
            }
        }

        return false;
    }

    static IEnumerable<string> LocalInstallerCandidates()
    {
        yield return Path.Combine(AppContext.BaseDirectory, InstallerFileName);
        yield return Path.Combine(AppContext.BaseDirectory, "drivers", InstallerFileName);
        yield return Path.Combine(AppPaths.DataRoot, "drivers", InstallerFileName);
    }

    static bool DownloadInstaller(string destination, ILogSink? log, CancellationToken cancellationToken, out FileStream? staged, out string error)
    {
        staged = null;
        error = string.Empty;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            log?.Info("скачиваю установщик PawnIO: " + DownloadUrl);
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(DownloadTimeoutMinutes));
            using HttpClient client = new() { Timeout = TimeSpan.FromMinutes(DownloadTimeoutMinutes) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("MiniFaner/1.0");
            using HttpResponseMessage response = client.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token).GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            {
                error = "сервер вернул код " + (int)response.StatusCode;
                return false;
            }

            if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
            {
                error = "ответ получен не по HTTPS";
                return false;
            }

            long? declared = response.Content.Headers.ContentLength;
            if (declared.HasValue && declared.Value > MaximumDownloadBytes)
            {
                error = "заявленный размер " + declared.Value + " байт превышает предел " + MaximumDownloadBytes;
                return false;
            }

            long total = 0;
            using (Stream source = response.Content.ReadAsStream(timeout.Token))
            using (FileStream target = new(destination, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, CopyBufferBytes, FileOptions.SequentialScan))
            {
                byte[] buffer = new byte[CopyBufferBytes];
                while (true)
                {
                    int read = source.ReadAsync(buffer, 0, buffer.Length, timeout.Token).GetAwaiter().GetResult();
                    if (read <= 0)
                    {
                        break;
                    }

                    total += read;
                    if (total > MaximumDownloadBytes)
                    {
                        error = "размер загрузки превысил предел " + MaximumDownloadBytes + " байт";
                        return false;
                    }

                    target.Write(buffer, 0, read);
                }

                target.Flush();
                if (total != ExpectedLength || target.Length != ExpectedLength)
                {
                    error = "размер загруженного файла " + total + " байт, ожидается " + ExpectedLength;
                    return false;
                }

                string hash = ComputeSha256(target);
                if (!string.Equals(hash, ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    error = "SHA-256 " + hash + " не совпадает с ожидаемой " + ExpectedSha256;
                    return false;
                }
            }

            FileStream verified = new(destination, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!VerifyInstallerHandle(verified, destination, out string verifyError))
            {
                verified.Dispose();
                error = verifyError;
                return false;
            }

            staged = verified;
            log?.Info("установщик PawnIO загружен и проверен, SHA-256 " + ExpectedSha256);
            return true;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            error = "загрузка установщика PawnIO не завершилась за " + DownloadTimeoutMinutes + " мин";
            return false;
        }
        catch (OperationCanceledException)
        {
            error = "загрузка установщика PawnIO отменена";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.GetType().Name + ": " + ex.Message;
            return false;
        }
    }

    static bool VerifyInstallerHandle(FileStream stream, string path, out string error)
    {
        error = string.Empty;
        if (IsReparsePoint(path))
        {
            error = path + ": путь является точкой повторной обработки";
            return false;
        }

        if (stream.Length != ExpectedLength)
        {
            error = path + ": размер " + stream.Length + " байт, ожидается " + ExpectedLength;
            return false;
        }

        string actual = ComputeSha256(stream);
        if (!string.Equals(actual, ExpectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            error = path + ": SHA-256 " + actual + " не совпадает с ожидаемой " + ExpectedSha256;
            return false;
        }

        return true;
    }

    static string ComputeSha256(FileStream stream)
    {
        stream.Position = 0;
        string hash = Convert.ToHexString(SHA256.HashData(stream));
        stream.Position = 0;
        return hash;
    }

    static void CopyStream(Stream source, Stream target, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[CopyBufferBytes];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int read = source.Read(buffer, 0, buffer.Length);
            if (read <= 0)
            {
                break;
            }

            target.Write(buffer, 0, read);
        }

        target.Flush();
    }

    static bool RunInstaller(string path, ILogSink? log, CancellationToken cancellationToken, out string error)
    {
        error = string.Empty;
        string workingDirectory = Environment.SystemDirectory;
        if (string.IsNullOrWhiteSpace(workingDirectory))
        {
            workingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
        }

        ProcessStartInfo start = new(path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = workingDirectory,
        };
        start.ArgumentList.Add("-install");
        start.ArgumentList.Add("-silent");

        log?.Info("запускаю установщик PawnIO с аргументами -install -silent");
        try
        {
            using Process? process = Process.Start(start);
            if (process == null)
            {
                error = "установщик PawnIO не запустился";
                return false;
            }

            Stopwatch elapsed = Stopwatch.StartNew();
            while (!process.WaitForExit(250))
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    Terminate(process);
                    error = "установка PawnIO отменена";
                    return false;
                }

                if (elapsed.ElapsedMilliseconds >= InstallTimeoutMilliseconds)
                {
                    Terminate(process);
                    error = "установщик PawnIO не завершился за " + InstallTimeoutMilliseconds / 1000 + " с";
                    return false;
                }
            }

            int exitCode = process.ExitCode;
            if (exitCode != 0)
            {
                error = "установщик PawnIO завершился с кодом " + exitCode;
                return false;
            }

            log?.Info("установщик PawnIO завершился с кодом 0");
            return true;
        }
        catch (Exception ex)
        {
            error = "не удалось запустить установщик PawnIO: " + ex.GetType().Name + ": " + ex.Message;
            return false;
        }
    }

    static void Terminate(Process process)
    {
        try
        {
            process.Kill(true);
            process.WaitForExit(5000);
        }
        catch
        {
        }
    }

    static void WaitForDevice(CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < ProbeAttempts; attempt++)
        {
            if (IsAvailable())
            {
                return;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            Thread.Sleep(ProbeDelayMilliseconds);
        }
    }

    static bool IsElevated()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            WindowsPrincipal principal = new(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    static bool IsReparsePoint(string path)
    {
        try
        {
            FileAttributes attributes = File.GetAttributes(path);
            return (attributes & FileAttributes.ReparsePoint) != 0;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
        catch
        {
            return true;
        }
    }

    static void DeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }

    static void DeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }
        }
        catch
        {
        }
    }

    sealed class StagingDirectory : IDisposable
    {
        internal StagingDirectory(string directoryPath)
        {
            DirectoryPath = directoryPath;
        }

        internal string DirectoryPath { get; }

        public void Dispose()
        {
            DeleteDirectory(DirectoryPath);
        }
    }
}

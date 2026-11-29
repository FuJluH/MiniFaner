using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using MiniFaner.Core.Config;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Hardware;
using MiniFaner.Core.Hosting;

namespace MiniFaner.Core.Diagnostics;

public static class DiagnosticsExport
{
    const int CycleLimit = 600;
    const int LogTailLimit = 500;
    const int AppLogTailLimit = 200;

    public static IReadOnlyList<int> RawRegisters { get; } = new[]
    {
        ModelRegisters.TemperaturePrimary,
        ModelRegisters.TemperatureFallback,
        ModelRegisters.CapPrimary,
        ModelRegisters.DutyPrimary,
        ModelRegisters.DutySecondary,
        0x0298,
        0x0299,
        0x181E,
        0x181F,
        0x1820,
        0x1821,
    };

    public static string BuildRegisterMap(int chipId, string? modulePath, string? moduleError, Func<int, int> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        StringBuilder text = new();
        text.AppendLine("чип=" + FormatChip(chipId));
        text.AppendLine("модуль=" + (modulePath ?? string.Empty));
        text.AppendLine("ошибка_модуля=" + (moduleError ?? string.Empty));
        text.AppendLine("сырые_регистры=" + RawRegisters.Count.ToString(CultureInfo.InvariantCulture));
        foreach (int register in RawRegisters)
        {
            int value;
            try
            {
                value = read(register);
            }
            catch
            {
                value = -1;
            }

            text.Append("  ").Append(Hex(register)).Append('=').Append(value.ToString(CultureInfo.InvariantCulture)).AppendLine();
        }

        return text.ToString();
    }

    public static string Export(FanHost host, string? directory, out string error)
    {
        ArgumentNullException.ThrowIfNull(host);
        error = string.Empty;
        try
        {
            string target = CreateDirectory(DiagnosticsRoot(directory));
            WriteSmbios(target);
            WriteRegisters(host, target);
            WriteConfig(host, target);
            WriteProfiles(host, target);
            WriteModels(target);
            WriteCycles(host, target);
            WriteServiceTail(target);
            WriteAppTail(target);
            string[] files = { "summary.txt", "smbios.txt", "registers.txt", "config.json", @"profiles\*.json", @"models\*.json", "hot-cycles.csv", "service-tail.txt", "app-tail.txt" };
            WriteSummary(host, target, files);
            return target;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return string.Empty;
        }
    }

    static string DiagnosticsRoot(string? directory)
    {
        string root = Path.GetFullPath(AppPaths.DiagnosticsDirectory);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return root;
        }

        string requested = directory.Trim();
        string candidate = Path.IsPathRooted(requested)
            ? Path.GetFullPath(requested)
            : Path.GetFullPath(Path.Combine(root, requested));
        string relative = Path.GetRelativePath(root, candidate);
        bool outside = Path.IsPathRooted(relative)
            || relative == ".."
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
        if (relative != "." && outside)
        {
            throw new InvalidOperationException("каталог диагностики вне каталога службы: " + candidate);
        }

        return candidate;
    }

    static string CreateDirectory(string root)
    {
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string path = Path.Combine(root, stamp);
        int suffix = 2;
        while (Directory.Exists(path))
        {
            path = Path.Combine(root, stamp + "-" + suffix.ToString(CultureInfo.InvariantCulture));
            suffix++;
        }

        Directory.CreateDirectory(path);
        return path;
    }

    static void WriteSummary(FanHost host, string directory, IReadOnlyList<string> files)
    {
        MachineIdentity identity = MachineIdentity.Read();
        FanState state = host.CurrentState;
        MachineModel? model = host.Model;
        StringBuilder text = new();
        text.AppendLine("время=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        text.AppendLine("версия_продукта=" + ProductVersion());
        text.AppendLine("версия_ядра=" + AssemblyVersion(typeof(FanHost).Assembly));
        text.AppendLine("машина=" + host.MachineDescription);
        text.AppendLine("компьютер=" + identity.ComputerName);
        text.AppendLine("cpu=" + identity.CpuName);
        text.AppendLine("модель_id=" + (model?.Id ?? string.Empty));
        text.AppendLine("модель_имя=" + (model?.Name ?? string.Empty));
        text.AppendLine("источник_модели=" + (model?.Source ?? string.Empty));
        text.AppendLine("модель_выбрана=" + (model?.Id ?? "null"));
        text.AppendLine("переопределение_модели=" + (host.Config.Machine?.OverrideModel ?? string.Empty));
        text.AppendLine("чип=" + FormatChip(host.ChipId));
        text.AppendLine("поддерживается=" + (model != null ? "да" : "нет"));
        text.AppendLine("причина=" + host.UnsupportedReason);
        text.AppendLine("движок=" + (host.EngineIterations > 0 ? "работает" : "нет итераций"));
        text.AppendLine("режим=" + FanModes.ToRussian(state.Mode));
        text.AppendLine("профиль=" + host.ActiveProfile.Name);
        text.AppendLine("температура=" + state.Temp);
        text.AppendLine("обороты=" + state.Rpm);
        text.AppendLine("скорость=" + state.Duty);
        text.AppendLine("защита=" + (state.Guard ? "да" : "нет"));
        text.AppendLine("время_работы_с=" + state.UptimeSec);
        text.AppendLine("коррекций_скорости=" + host.DutyCorrections);
        text.AppendLine("округление_регистра_скорости=" + host.DutyQuantum);
        text.AppendLine("корректировок_подавлено_округлением=" + host.DutyQuantumSuppressed);
        text.AppendLine("коррекций_остановки=" + host.StopCorrections);
        text.AppendLine("таймер_высокого_разрешения=" + (host.TimerHighResolution ? "да" : "нет"));
        text.AppendLine("пропущенных_сроков=" + host.MissedDeadlines);
        text.AppendLine("коррекций_уровня=" + host.LevelCorrections);
        text.AppendLine("режим_удержания=" + host.HoldMode);
        text.AppendLine("опрос_удержания_мс=" + host.HoldPollMs);
        text.AppendLine("пропусков_шины=" + host.BusSkips);
        text.AppendLine("задержка_коррекции_минимум_мс=" + host.CorrectionLatencyMinMs.ToString("0.00", CultureInfo.InvariantCulture));
        text.AppendLine("задержка_коррекции_среднее_мс=" + host.CorrectionLatencyAverageMs.ToString("0.00", CultureInfo.InvariantCulture));
        text.AppendLine("задержка_коррекции_медиана_мс=" + host.CorrectionLatencyMedianMs.ToString("0.00", CultureInfo.InvariantCulture));
        text.AppendLine("задержка_коррекции_максимум_мс=" + host.CorrectionLatencyMaxMs.ToString("0.00", CultureInfo.InvariantCulture));
        text.AppendLine("несовпадений_скорости=" + host.DutyMismatches);
        text.AppendLine("проверок_скорости=" + host.ReadbackChecks);
        text.AppendLine("итог_сверки=несовпадений " + host.DutyMismatches + " из " + host.ReadbackChecks + " проверок");
        text.AppendLine("итераций_движка=" + host.EngineIterations);
        text.AppendLine("сбоев_записи=" + host.EngineWriteFailures);
        text.AppendLine("stop_entries=" + host.StopEntries);
        text.AppendLine("stop_exit_limit=" + host.StopExitLimit);
        text.AppendLine("stop_exit_guard=" + host.StopExitGuard);
        text.AppendLine("stop_exit_write_fail=" + host.StopExitWriteFail);
        text.AppendLine("stop_exit_mode=" + host.StopExitMode);
        text.AppendLine("stop_write_failures=" + host.StopWriteFailures);
        text.AppendLine("циклов_в_журнале=" + host.RecentCycles.Count);
        text.AppendLine("последняя_ошибка=" + (host.LastError ?? string.Empty));
        text.AppendLine("файлы=" + string.Join(", ", files));
        text.AppendLine("примечание=пакет содержит данные SMBIOS, настройки, файлы моделей, последние " + LogTailLimit + " строк журнала службы и последние " + AppLogTailLimit + " строк журнала приложения и предназначен для отправки разработчику");
        File.WriteAllText(Path.Combine(directory, "summary.txt"), text.ToString(), new UTF8Encoding(true));
    }

    static void WriteSmbios(string directory)
    {
        MachineIdentity identity = MachineIdentity.Read();
        StringBuilder text = new();
        text.AppendLine("SMBIOS");
        text.AppendLine("system=" + identity.SystemProductName);
        text.AppendLine("mfr=" + identity.SystemManufacturer);
        text.AppendLine("family=" + identity.SystemFamily);
        text.AppendLine("board=" + identity.BaseBoardProduct);
        text.AppendLine("rev=" + identity.BaseBoardVersion);
        text.AppendLine("bios=" + identity.BiosVersion);
        text.AppendLine("bios_date=" + identity.BiosReleaseDate);
        text.AppendLine("cpu=" + identity.CpuName);
        text.AppendLine("компьютер=" + identity.ComputerName);
        text.AppendLine();
        text.AppendLine(identity.Describe());
        File.WriteAllText(Path.Combine(directory, "smbios.txt"), text.ToString(), new UTF8Encoding(true));
    }

    static void WriteRegisters(FanHost host, string directory)
    {
        MachineModel? model = host.Model;
        FanState state = host.CurrentState;
        StringBuilder text = new();
        text.AppendLine("модель=" + (model?.Id ?? "не определена"));
        text.AppendLine("имя=" + (model?.Name ?? string.Empty));
        text.Append(BuildRegisterMap(host.ChipId, host.ModulePath, host.ModuleError, host.ReadRegisterForDiagnostics));
        if (model == null)
        {
            text.AppendLine("адреса недоступны: модель не определена, управление у прошивки");
            File.WriteAllText(Path.Combine(directory, "registers.txt"), text.ToString(), new UTF8Encoding(true));
            return;
        }

        text.AppendLine("температура_адрес=" + Hex(model.TempReg) + " значение=" + state.Temp);
        text.AppendLine("скорость_адрес=" + Hex(model.DutyReg) + " значение=" + state.Duty);
        text.AppendLine("уровень_адрес=" + Hex(model.LevelReg) + " значение=" + model.LevelValue);
        text.AppendLine("потолок_адрес=" + CapAddress(model) + " значение=" + model.CapValue);
        text.AppendLine("обороты_адрес=" + RpmAddress(model) + " значение=" + state.Rpm);
        text.AppendLine("тахометр=" + (model.HasTachometer ? "да" : "нет"));
        text.AppendLine("min_duty=" + model.MinDuty);
        text.AppendLine("max_duty=" + model.MaxDuty);
        text.AppendLine("запрещённые_значения=" + (model.KnownUnsafe.Count == 0 ? "нет" : string.Join(", ", model.KnownUnsafe)));
        text.AppendLine("карта_скорости=");
        if (model.DutyMap.Count == 0)
        {
            text.AppendLine("  нет данных");
        }
        else
        {
            foreach (int[] row in model.DutyMap)
            {
                text.AppendLine("  " + string.Join(" ", row));
            }
        }

        File.WriteAllText(Path.Combine(directory, "registers.txt"), text.ToString(), new UTF8Encoding(true));
    }

    static void WriteConfig(FanHost host, string directory)
    {
        string json = JsonSerializer.Serialize(host.Config, ConfigStore.JsonOptions);
        File.WriteAllText(Path.Combine(directory, "config.json"), json, new UTF8Encoding(false));
    }

    static void WriteProfiles(FanHost host, string directory)
    {
        string profiles = Path.Combine(directory, "profiles");
        Directory.CreateDirectory(profiles);
        HashSet<string> used = new(StringComparer.OrdinalIgnoreCase);
        foreach (EngineProfile profile in host.Profiles)
        {
            string name = SafeFileName(profile.Name);
            if (!used.Add(name))
            {
                int suffix = 2;
                string candidate = name;
                while (!used.Add(candidate))
                {
                    candidate = name + "-" + suffix.ToString(CultureInfo.InvariantCulture);
                    suffix++;
                }

                name = candidate;
            }

            string json = JsonSerializer.Serialize(profile, ConfigStore.JsonOptions);
            File.WriteAllText(Path.Combine(profiles, name + ".json"), json, new UTF8Encoding(false));
        }
    }

    static void WriteModels(string directory)
    {
        string models = Path.Combine(directory, "models");
        Directory.CreateDirectory(models);
        string source = AppPaths.ModelsDirectory;
        if (!Directory.Exists(source))
        {
            return;
        }

        string[] files;
        try
        {
            files = Directory.GetFiles(source, "*.json");
        }
        catch
        {
            return;
        }

        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        foreach (string file in files)
        {
            try
            {
                File.Copy(file, Path.Combine(models, Path.GetFileName(file)), true);
            }
            catch
            {
            }
        }
    }

    static void WriteCycles(FanHost host, string directory)
    {
        StringBuilder text = new();
        text.AppendLine("time_ms,raw_temp,avg_temp,written,readback,rpm,target,profile,guard,stop,limit");
        IReadOnlyList<EngineCycle> cycles = host.RecentCycles;
        int start = Math.Max(0, cycles.Count - CycleLimit);
        for (int index = start; index < cycles.Count; index++)
        {
            EngineCycle cycle = cycles[index];
            text.Append(cycle.TimestampMs.ToString(CultureInfo.InvariantCulture)).Append(',');
            text.Append(cycle.RawTemp.ToString(CultureInfo.InvariantCulture)).Append(',');
            text.Append(cycle.SmoothedTemp.ToString("0.0", CultureInfo.InvariantCulture)).Append(',');
            text.Append(cycle.WrittenDuty.ToString(CultureInfo.InvariantCulture)).Append(',');
            text.Append(cycle.ReadbackDuty.ToString(CultureInfo.InvariantCulture)).Append(',');
            text.Append(cycle.Rpm.ToString(CultureInfo.InvariantCulture)).Append(',');
            text.Append(cycle.Target.ToString(CultureInfo.InvariantCulture)).Append(',');
            text.Append(Csv(cycle.ProfileName)).Append(',');
            text.Append(cycle.Guard ? "1" : "0").Append(',');
            text.Append(cycle.Stop ? "1" : "0").Append(',');
            text.Append(cycle.StopLimitC.ToString(CultureInfo.InvariantCulture)).AppendLine();
        }

        File.WriteAllText(Path.Combine(directory, "hot-cycles.csv"), text.ToString(), new UTF8Encoding(true));
    }

    static void WriteServiceTail(string directory)
    {
        WriteTail(AppPaths.LogFile, Path.Combine(directory, "service-tail.txt"), LogTailLimit);
    }

    static void WriteAppTail(string directory)
    {
        WriteTail(AppPaths.AppLogFile, Path.Combine(directory, "app-tail.txt"), AppLogTailLimit);
    }

    static void WriteTail(string path, string target, int limit)
    {
        StringBuilder text = new();
        try
        {
            if (!File.Exists(path))
            {
                text.AppendLine("журнал не найден: " + path);
            }
            else
            {
                Queue<string> tail = new();
                using (FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader reader = new(stream, Encoding.UTF8, true))
                {
                    string? line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        tail.Enqueue(line);
                        while (tail.Count > limit)
                        {
                            tail.Dequeue();
                        }
                    }
                }

                foreach (string line in tail)
                {
                    text.AppendLine(line);
                }
            }
        }
        catch (Exception ex)
        {
            text.AppendLine("журнал не прочитан: " + path + ", " + ex.Message);
        }

        File.WriteAllText(target, text.ToString(), new UTF8Encoding(true));
    }

    static string ProductVersion()
    {
        Assembly? entry = Assembly.GetEntryAssembly();
        string version = entry != null ? AssemblyVersion(entry) : AssemblyVersion(typeof(FanHost).Assembly);
        return "MiniFaner " + version;
    }

    static string AssemblyVersion(Assembly assembly)
    {
        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }

    static string FormatChip(int chipId)
    {
        return chipId < 0 ? "не определён" : "0x" + chipId.ToString("X4", CultureInfo.InvariantCulture);
    }

    static string Hex(int register)
    {
        return "0x" + register.ToString("X4", CultureInfo.InvariantCulture);
    }

    static string CapAddress(MachineModel model)
    {
        return model.CapReg == ModelRegisters.NoRegister ? "не используется" : Hex(model.CapReg);
    }

    static string RpmAddress(MachineModel model)
    {
        if (!model.HasTachometer)
        {
            return "нет";
        }

        string addresses = Hex(model.Rpm.HiAddr) + ":" + Hex(model.Rpm.LoAddr);
        return model.Rpm.ResolvedKind == RpmKind.Counter
            ? addresses + " (счётчик, делитель " + model.Rpm.Divisor.ToString(CultureInfo.InvariantCulture) + ")"
            : addresses + " (big-endian)";
    }

    static string Csv(string value)
    {
        string text = value ?? string.Empty;
        if (text.IndexOfAny(new[] { ',', '"', ';', '\n', '\r' }) < 0)
        {
            return text;
        }

        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    static string SafeFileName(string name)
    {
        string text = string.IsNullOrWhiteSpace(name) ? "profile" : name.Trim();
        foreach (char invalid in Path.GetInvalidFileNameChars())
        {
            text = text.Replace(invalid, '_');
        }

        return text;
    }
}
using System.Diagnostics;
using System.Text;
using MiniFaner.Core.Hardware;
using MiniFaner.Core.Localization;
using MiniFaner.Core.Logging;

namespace MiniFaner.Core.Calibration;

public sealed class CalibrationRunner
{
    const int SafeMinDuty = 18;
    const int SafeMaxDuty = 180;
    const int MaxConsecutiveFaults = 3;
    const int BaselineWriteCount = 3;
    const int BaselineWriteGapMs = 100;
    const int RetryDelayMs = 20;
    const int SampleReadAttempts = 3;
    const int SafeDutyLimit = 180;
    const int MinRisingSteps = 6;
    const int LevelRegisterValue = 6;
    const int MinUsableMetricMax = 300;
    const int MaxPlausibleMetric = 8000;
    const int MinCorrelationPoints = 4;

    static readonly MetricKind[] MetricCandidates =
    {
        MetricKind.Be298,
        MetricKind.Be181E,
        MetricKind.Be1820,
        MetricKind.Be35,
        MetricKind.Be181ECounter,
    };

    readonly IFanHardware _hardware;
    readonly ILogSink _log;
    volatile bool _aborted;

    public CalibrationRunner(IFanHardware hardware, ILogSink log)
    {
        _hardware = hardware;
        _log = log;
    }

    public void Abort()
    {
        _aborted = true;
    }

    public CalibrationResult Run(MachineIdentity identity, int chipHigh, int chipLow, CalibrationOptions options, Action<CalibrationProgress>? progress, CancellationToken token)
    {
        CalibrationResult result = new();
        EcSession ec = new(_hardware);
        ProgressSink sink = new(progress);
        StringBuilder report = new();

        report.AppendLine(L.T("=== калибровка MiniFaner (FIREBAT AM02 / GMKtec M5 Plus) ===", "=== MiniFaner calibration (FIREBAT AM02 / GMKtec M5 Plus) ==="));
        report.AppendLine(L.F("время: {0}", "time: {0}", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")));
        report.AppendLine(L.F("машина: {0}", "machine: {0}", identity.Describe()));
        report.AppendLine(L.F("чип EC: 0x{0} 0x{1}", "EC chip: 0x{0} 0x{1}", chipHigh.ToString("X2"), chipLow.ToString("X2")));
        _log.Info("калибровка: старт, " + identity.Describe());

        bool writeLevel = true;
        int tempReg = -1;
        int capValue = -1;
        int baselineDuty = -1;
        int baselineRegister = ModelRegisters.DutyPrimary;
        Dictionary<int, int> baseline = new();

        try
        {
            sink.Report("identity", L.T("проверка связи с EC", "checking the EC link"), 3);
            if (!_hardware.IsOpen)
            {
                return Fail(result, report, L.T("нет связи с EC", "no EC connection"));
            }

            sink.Report("temp", L.T("поиск регистра температуры", "searching for the temperature register"), 6);
            tempReg = FindTemperatureRegister(ec, options, report);
            if (tempReg < 0)
            {
                if (ec.Failed)
                {
                    return Fail(result, report, ec.FaultError());
                }

                return Fail(result, report, L.T("регистр температуры не найден", "temperature register not found"));
            }

            result.TempRegister = tempReg;
            report.AppendLine(L.F("регистр температуры: 0x{0}", "temperature register: 0x{0}", tempReg.ToString("X4")));

            baseline = CaptureBaseline(ec, options, report);
            if (ec.Failed)
            {
                return Fail(result, report, ec.FaultError());
            }

            baselineDuty = baseline.TryGetValue(baselineRegister, out int initialDuty) ? initialDuty : -1;
            report.AppendLine(L.F("исходная скорость 0x{0}: {1}", "baseline speed 0x{0}: {1}", baselineRegister.ToString("X4"), Describe(baselineDuty)));
            if (options.CapRegister > 0)
            {
                capValue = ec.Read(options.CapRegister);
                report.AppendLine(L.F("исходный порог скорости 0x{0}: {1}", "baseline speed cap 0x{0}: {1}", options.CapRegister.ToString("X4"), Describe(capValue)));
            }
            else
            {
                report.AppendLine(L.T("порог скорости: регистр не используется, значение не читается и не восстанавливается", "speed cap: the register is not used, the value is neither read nor restored"));
            }

            if (!Sleep(token, options.WriteIntervalMs))
            {
                return Cancel(result, report);
            }

            sink.Report("duty_register", L.T("поиск живого регистра скорости", "searching for the live speed register"), 10);
            int dutyReg = FindDutyRegister(ec, options, report, baseline, writeLevel, out string? reason);
            if (dutyReg < 0)
            {
                if (Stopped(token))
                {
                    return Cancel(result, report);
                }

                if (ec.Failed)
                {
                    return Fail(result, report, ec.FaultError());
                }

                return Fail(result, report, reason ?? L.T("живой регистр скорости не найден", "live speed register not found"));
            }

            result.DutyRegister = dutyReg;
            baselineRegister = dutyReg;
            baselineDuty = baseline.TryGetValue(dutyReg, out int liveDuty) ? liveDuty : baselineDuty;
            report.AppendLine(L.F("живой регистр скорости: 0x{0}, исходная скорость {1}", "live speed register: 0x{0}, baseline speed {1}", dutyReg.ToString("X4"), Describe(baselineDuty)));
            if (baselineDuty < 0)
            {
                return Fail(result, report, L.T("исходная скорость живого регистра не прочитана, калибровка остановлена до записи ступеней", "baseline speed of the live register was not read, calibration stopped before writing steps"));
            }

            List<CalibrationSample> samples = new();
            int[] duties = EffectiveDuties(options);
            int total = duties.Length;
            if (total == 0)
            {
                return Fail(result, report, L.F("список проверяемых скоростей пуст или выходит за безопасный диапазон {0}..{1}", "the list of duties to test is empty or outside the safe {0}..{1} range", SafeMinDuty, SafeMaxDuty));
            }

            int lastDuty = 0;
            int lastTemp = 0;
            for (int index = 0; index < total; index++)
            {
                if (Stopped(token))
                {
                    return Cancel(result, report);
                }

                int duty = duties[index];
                int step = index + 1;
                int percent = SweepPercent(index, total);
                int temp = ec.ReadRetry(tempReg, 2);
                if (temp < 0)
                {
                    if (ec.Failed)
                    {
                        return Fail(result, report, ec.FaultError());
                    }

                    return Fail(result, report, L.F("температура не прочитана на шаге {0} из {1}", "temperature was not read at step {0} of {1}", step, total));
                }

                if (temp >= options.AbortTemp)
                {
                    report.AppendLine(L.F("аварийный останов: температура {0} C", "emergency stop: temperature {0} C", temp));
                    return Fail(result, report, L.F("температура {0} C, калибровка остановлена", "temperature {0} C, calibration stopped", temp));
                }

                report.AppendLine(L.F("шаг {0}/{1}: скорость {2}, температура {3} C", "step {0}/{1}: speed {2}, temperature {3} C", step, total, duty, temp));
                int stepPercent = percent;
                sink.Report("sweep", L.F("удержание скорости {0}, шаг {1} из {2}, температура {3} C", "holding speed {0}, step {1} of {2}, temperature {3} C", duty, step, total, temp), stepPercent, duty, temp, step, total);

                HoldResult held = HoldDuty(ec, dutyReg, duty, tempReg, options, writeLevel, token, measured =>
                    sink.Report("sweep", L.F("удержание скорости {0}, шаг {1} из {2}, температура {3} C", "holding speed {0}, step {1} of {2}, temperature {3} C", duty, step, total, measured), stepPercent, duty, measured, step, total));

                if (held.Status == HoldStatus.Cancelled)
                {
                    return Cancel(result, report);
                }

                if (held.Status == HoldStatus.Fault)
                {
                    return Fail(result, report, ec.FaultError());
                }

                if (held.Status == HoldStatus.TempAbort)
                {
                    report.AppendLine(L.F("аварийный останов: температура {0} C", "emergency stop: temperature {0} C", held.Temp));
                    return Fail(result, report, L.F("температура {0} C, калибровка остановлена", "temperature {0} C, calibration stopped", held.Temp));
                }

                Sample sample = held.Value;
                CalibrationSample entry = new()
                {
                    Duty = duty,
                    Temp = sample.Temp,
                    Be298 = sample.Be298,
                    Be181E = sample.Be181E,
                    Be1820 = sample.Be1820,
                    Be35 = sample.Be35,
                };
                samples.Add(entry);
                lastDuty = duty;
                lastTemp = entry.Temp;
                report.AppendLine(L.F("скорость {0} | темп {1} | be298 {2} | be181e {3} | be1820 {4} | be35 {5}", "speed {0} | temp {1} | be298 {2} | be181e {3} | be1820 {4} | be35 {5}", duty, entry.Temp, entry.Be298, entry.Be181E, entry.Be1820, entry.Be35));
                _log.Debug("калибровка: шаг " + step + " duty=" + duty + " temp=" + entry.Temp);
                sink.Report("sweep", L.F("шаг {0} из {1} завершён: скорость {2}, температура {3} C", "step {0} of {1} complete: speed {2}, temperature {3} C", step, total, duty, entry.Temp), SweepPercent(step, total), duty, entry.Temp, step, total);
            }

            if (Stopped(token))
            {
                return Cancel(result, report);
            }

            result.Samples = samples;
            sink.Report("analyze", L.T("анализ результатов", "analyzing results"), 94, lastDuty, lastTemp, total, total);
            MetricKind chosen = ChooseMetric(samples, options, report);
            result.ChosenMetric = chosen;
            if (MetricKinds.IsCounter(chosen))
            {
                report.AppendLine(L.F("счётчиковая метрика оборотов: модель сохранена с источником counter и делителем {0}, обороты считаются как {0} / значение 0x181E:0x181F", "counter tachometer metric: model saved with counter source and divisor {0}, RPM is {0} / value of 0x181E:0x181F", MetricKinds.TachCounterDivisor));
                _log.Info("калибровка: метрика counter, делитель " + MetricKinds.TachCounterDivisor);
            }

            int maxDuty = FindMaxDuty(samples, chosen, options, report);
            report.AppendLine(L.F("выбранная метрика оборотов: {0}", "selected tachometer metric: {0}", MetricKinds.ToRussian(chosen)));
            report.AppendLine(L.F("рабочий максимум скорости: {0}", "working speed maximum: {0}", maxDuty));

            MachineModel model = BuildModel(identity, chipHigh, chipLow, options, tempReg, dutyReg, chosen, maxDuty, samples);
            result.Model = model;
            result.ModelId = model.Id;
            report.AppendLine(L.F("модель: {0} ({1})", "model: {0} ({1})", model.Id, model.Name));
            _log.Info("калибровка: завершена, dutyReg=0x" + dutyReg.ToString("X4") + " maxDuty=" + maxDuty);

            result.Success = true;
            sink.Report("done", L.T("калибровка завершена", "calibration complete"), 100, lastDuty, lastTemp, total, total, false);
            return result;
        }
        catch (Exception ex)
        {
            _log.Exception("калибровка", ex);
            return Fail(result, report, ex.Message);
        }
        finally
        {
            try
            {
                RestoreBaseline(ec, report, baselineRegister, baselineDuty, options, capValue, tempReg, writeLevel);
            }
            catch (Exception ex)
            {
                _log.Exception("калибровка: восстановление исходной скорости", ex);
                report.AppendLine(L.F("восстановление исходной скорости не удалось: {0}", "restoring the baseline speed failed: {0}", ex.Message));
            }

            if (writeLevel)
            {
                try
                {
                    ec.Write(ModelRegisters.LevelPrimary, LevelRegisterValue);
                }
                catch (Exception ex)
                {
                    _log.Exception("калибровка: удержание уровня", ex);
                }
            }

            report.AppendLine(result.Success ? L.T("=== готово ===", "=== done ===") : result.Cancelled ? L.T("=== отменено ===", "=== cancelled ===") : L.T("=== прервано ===", "=== aborted ==="));
            result.Report = report.ToString();
        }
    }

    int FindTemperatureRegister(EcSession ec, CalibrationOptions options, StringBuilder report)
    {
        int primary = ec.Read(options.TempRegisterPrimary);
        int fallback = ec.Read(options.TempRegisterFallback);
        report.AppendLine(L.F("температура: 0x{0}={1}, 0x{2}={3}", "temperature: 0x{0}={1}, 0x{2}={3}", options.TempRegisterPrimary.ToString("X4"), Describe(primary), options.TempRegisterFallback.ToString("X4"), Describe(fallback)));
        if (primary >= 5 && primary <= 115)
        {
            return options.TempRegisterPrimary;
        }

        if (fallback >= 5 && fallback <= 115)
        {
            return options.TempRegisterFallback;
        }

        return -1;
    }

    Dictionary<int, int> CaptureBaseline(EcSession ec, CalibrationOptions options, StringBuilder report)
    {
        Dictionary<int, int> baseline = new();
        List<int> registers = new() { ModelRegisters.DutyPrimary };
        foreach (int reg in options.DutyRegisters)
        {
            if (!registers.Contains(reg))
            {
                registers.Add(reg);
            }
        }

        foreach (int reg in registers)
        {
            if (baseline.ContainsKey(reg))
            {
                continue;
            }

            int value = ec.Read(reg);
            report.AppendLine(L.F("исходное значение 0x{0}: {1}", "baseline value 0x{0}: {1}", reg.ToString("X4"), Describe(value)));
            if (value >= 0)
            {
                baseline[reg] = value;
            }

            if (ec.Failed)
            {
                break;
            }
        }

        return baseline;
    }

    static int[] EffectiveDuties(CalibrationOptions options)
    {
        SortedSet<int> values = new();
        foreach (int duty in options.Duties)
        {
            if (duty >= SafeMinDuty && duty <= SafeMaxDuty)
            {
                values.Add(duty);
            }
        }

        int[] result = new int[values.Count];
        values.CopyTo(result);
        return result;
    }

    int FindDutyRegister(EcSession ec, CalibrationOptions options, StringBuilder report, Dictionary<int, int> baseline, bool writeLevel, out string? reason)
    {
        reason = null;
        int probeDuty = Math.Clamp(options.ProbeDuty, SafeMinDuty, SafeMaxDuty);
        int register = ModelRegisters.DutyPrimary;
        int original = baseline.TryGetValue(register, out int captured) ? captured : -1;
        if (writeLevel)
        {
            ec.Write(ModelRegisters.LevelPrimary, LevelRegisterValue);
        }

        ec.Write(register, probeDuty);
        if (ec.WriteFailed)
        {
            reason = L.F("запись скорости {0} в 0x{1} не выполнена", "writing speed {0} to 0x{1} failed", probeDuty, register.ToString("X4"));
            return -1;
        }

        int readback = ec.Read(register);
        report.AppendLine(L.F("живой регистр скорости: 0x{0} (фиксированный), было {1}, запись {2}, чтение {3}", "live speed register: 0x{0} (fixed), was {1}, wrote {2}, read {3}", register.ToString("X4"), Describe(original), probeDuty, Describe(readback)));
        return register;
    }

    void RestoreBaseline(EcSession ec, StringBuilder report, int dutyReg, int baselineDuty, CalibrationOptions options, int capValue, int tempReg, bool writeLevel)
    {
        if (capValue >= 0 && options.CapRegister > 0)
        {
            int currentCap = ec.Read(options.CapRegister);
            if (currentCap >= 0 && currentCap != capValue && ec.Write(options.CapRegister, capValue))
            {
                report.AppendLine(L.F("восстановление: порог скорости 0x{0} возвращён к {1}", "restore: speed cap 0x{0} returned to {1}", options.CapRegister.ToString("X4"), capValue));
            }
        }

        if (dutyReg < 0)
        {
            report.AppendLine(L.T("восстановление: регистр скорости неизвестен, запись прекращена, прошивка вернёт свою кривую за 1-3 с", "restore: speed register is unknown, writing stopped, firmware restores its curve within 1-3 s"));
            return;
        }

        if (baselineDuty < 0)
        {
            report.AppendLine(L.T("восстановление: исходная скорость не прочитана, запись прекращена, прошивка вернёт свою кривую за 1-3 с", "restore: baseline speed was not read, writing stopped, firmware restores its curve within 1-3 s"));
            return;
        }

        int safeDuty = Math.Clamp(baselineDuty, SafeMinDuty, SafeMaxDuty);
        for (int attempt = 0; attempt < BaselineWriteCount; attempt++)
        {
            if (tempReg > 0)
            {
                int temp = ec.Read(tempReg);
                if (temp >= options.AbortTemp)
                {
                    report.AppendLine(L.F("восстановление: температура {0} C, запись прекращена, прошивка вернёт свою кривую", "restore: temperature {0} C, writing stopped, firmware restores its curve", temp));
                    return;
                }
            }

            ec.Write(dutyReg, safeDuty);
            if (!_aborted && attempt < BaselineWriteCount - 1)
            {
                Thread.Sleep(BaselineWriteGapMs);
            }
        }

        if (writeLevel)
        {
            ec.Write(ModelRegisters.LevelPrimary, LevelRegisterValue);
        }

        if (_aborted)
        {
            report.AppendLine(L.F("восстановление после остановки: исходная скорость {0} записана в 0x{1} без выдержек", "restore after stop: baseline speed {0} written to 0x{1} without delays", safeDuty, dutyReg.ToString("X4")));
        }
        else
        {
            report.AppendLine(L.F("восстановление: исходная скорость {0} записана в 0x{1} три раза с шагом 100 мс; запись прекращена, прошивка вернёт свою кривую за 1-3 с", "restore: baseline speed {0} written to 0x{1} three times with 100 ms gaps; writing stopped, firmware restores its curve within 1-3 s", safeDuty, dutyReg.ToString("X4")));
        }
        _log.Info("калибровка: восстановлена исходная скорость " + safeDuty + " в 0x" + dutyReg.ToString("X4"));
    }

    HoldResult HoldDuty(EcSession ec, int dutyReg, int duty, int tempReg, CalibrationOptions options, bool writeLevel, CancellationToken token, Action<int>? onTemp)
    {
        int safeDuty = Math.Clamp(duty, SafeMinDuty, SafeMaxDuty);
        Stopwatch watch = Stopwatch.StartNew();
        int sampleAttempts = 0;
        while (true)
        {
            if (Stopped(token))
            {
                return HoldResult.Cancelled();
            }

            if (writeLevel)
            {
                ec.Write(ModelRegisters.LevelPrimary, LevelRegisterValue);
            }

            ec.Write(dutyReg, safeDuty);
            if (ec.WriteFailed)
            {
                return HoldResult.Fault();
            }

            if (!Sleep(token, options.WriteIntervalMs))
            {
                return HoldResult.Cancelled();
            }

            int temp = ec.Read(tempReg);
            if (temp < 0)
            {
                if (ec.ReadFailed)
                {
                    return HoldResult.Fault();
                }
            }
            else
            {
                onTemp?.Invoke(temp);
                if (temp >= options.AbortTemp)
                {
                    return HoldResult.TempAbort(temp);
                }
            }

            if (watch.ElapsedMilliseconds < options.HoldMs - options.WriteIntervalMs)
            {
                continue;
            }

            Sample? sample = ReadSample(ec, tempReg, options);
            if (sample == null)
            {
                if (ec.Failed)
                {
                    return HoldResult.Fault();
                }

                sampleAttempts++;
                if (sampleAttempts >= SampleReadAttempts)
                {
                    return HoldResult.Fault();
                }

                continue;
            }

            if (sample.Value.Temp >= options.AbortTemp)
            {
                return HoldResult.TempAbort(sample.Value.Temp);
            }

            return HoldResult.Ok(sample.Value);
        }
    }

    Sample? ReadSample(EcSession ec, int tempReg, CalibrationOptions options)
    {
        int resolved = tempReg > 0 ? tempReg : options.TempRegisterPrimary;
        int temp = ec.Read(resolved);
        int be298 = ReadBe(ec, 0x0298, 0x0299);
        int be181e = ReadBe(ec, 0x181F, 0x181E);
        int be1820 = ReadBe(ec, 0x1821, 0x1820);
        int be35 = ReadBe(ec, 0x0035, 0x0036);
        if (temp < 0 || be298 < 0 || be181e < 0 || be1820 < 0 || be35 < 0)
        {
            return null;
        }

        return new Sample(temp, be298, be181e, be1820, be35);
    }

    static int ReadBe(EcSession ec, int highAddress, int lowAddress)
    {
        int high = ec.Read(highAddress);
        int low = ec.Read(lowAddress);
        if (high < 0 || low < 0)
        {
            return -1;
        }

        return (high << 8) | low;
    }

    MetricKind ChooseMetric(List<CalibrationSample> samples, CalibrationOptions options, StringBuilder report)
    {
        int minSteps = Math.Max(options.RpmRiseMinSteps, MinRisingSteps);
        int minMax = Math.Max(options.RpmRiseThreshold, MinUsableMetricMax);
        MetricKind best = MetricKind.None;
        int bestRising = 0;
        int bestMax = 0;
        double bestRho = 0;
        foreach (MetricKind kind in MetricCandidates)
        {
            MetricStat stat = AnalyzeMetric(samples, kind);
            report.AppendLine(L.F("метрика {0}: рост {1}, максимум {2}, ро Спирмена {3}", "metric {0}: rise {1}, max {2}, Spearman rho {3}", MetricKinds.ToRussian(kind), stat.Rising, Describe(stat.Max), stat.Rho.ToString("0.000")) + (stat.Invalid > 0 ? L.F(", пропусков {0}", ", skipped {0}", stat.Invalid) : string.Empty) + (stat.Plausible ? string.Empty : L.F(", значения вне 0..{0}", ", values outside 0..{0}", MaxPlausibleMetric)));
            bool accepted = stat.Plausible && stat.Max >= minMax && stat.Rising >= minSteps && stat.Rho >= options.MetricMinCorrelation;
            if (accepted && (stat.Rho > bestRho || (Math.Abs(stat.Rho - bestRho) < 0.0001 && stat.Max > bestMax)))
            {
                best = kind;
                bestRising = stat.Rising;
                bestMax = stat.Max;
                bestRho = stat.Rho;
            }
        }

        if (best == MetricKind.None)
        {
            report.AppendLine(L.F("внимание: метрика оборотов не выбрана: нужен рост >= {0} шагов, максимум >= {1}, ро Спирмена >= {2} и значения в 0..{3}; предел скорости {4} — безопасный предел, требуется слуховая проверка", "note: tachometer metric not selected: rise >= {0} steps, max >= {1}, Spearman rho >= {2} and values within 0..{3} required; speed cap {4} is a safe limit, audible check required", minSteps, minMax, options.MetricMinCorrelation.ToString("0.00"), MaxPlausibleMetric, SafeDutyLimit));
        }
        else
        {
            report.AppendLine(L.F("метрика выбрана по ро Спирмена {0}, росту {1} шагов и максимуму {2}", "metric selected by Spearman rho {0}, rise of {1} steps and max {2}", bestRho.ToString("0.000"), bestRising, bestMax));
        }

        return best;
    }

    static MetricStat AnalyzeMetric(List<CalibrationSample> samples, MetricKind kind)
    {
        List<int> duties = new();
        List<int> values = new();
        int invalid = 0;
        bool plausible = true;
        foreach (CalibrationSample sample in samples)
        {
            int value = MetricKinds.SampleValue(sample, kind);
            if (value < 0)
            {
                invalid++;
                continue;
            }

            if (value > MaxPlausibleMetric)
            {
                plausible = false;
                continue;
            }

            duties.Add(sample.Duty);
            values.Add(value);
        }

        int max = -1;
        int peak = -1;
        for (int index = 0; index < values.Count; index++)
        {
            if (values[index] > max)
            {
                max = values[index];
                peak = index;
            }
        }

        if (!plausible || peak < 0)
        {
            return new MetricStat(max, 0, 0, invalid, plausible);
        }

        int rising = 0;
        for (int index = 1; index <= peak; index++)
        {
            if (values[index] > values[index - 1])
            {
                rising++;
            }
        }

        int count = peak + 1;
        double rho = count >= MinCorrelationPoints ? Spearman(duties, values, count) : 0;
        return new MetricStat(max, rising, rho, invalid, plausible);
    }

    static double Spearman(List<int> duties, List<int> values, int count)
    {
        double[] ranksX = Ranks(duties, count);
        double[] ranksY = Ranks(values, count);
        double meanX = 0;
        double meanY = 0;
        for (int index = 0; index < count; index++)
        {
            meanX += ranksX[index];
            meanY += ranksY[index];
        }

        meanX /= count;
        meanY /= count;
        double covariance = 0;
        double varianceX = 0;
        double varianceY = 0;
        for (int index = 0; index < count; index++)
        {
            double dx = ranksX[index] - meanX;
            double dy = ranksY[index] - meanY;
            covariance += dx * dy;
            varianceX += dx * dx;
            varianceY += dy * dy;
        }

        if (varianceX <= 0 || varianceY <= 0)
        {
            return 0;
        }

        return covariance / Math.Sqrt(varianceX * varianceY);
    }

    static double[] Ranks(List<int> values, int count)
    {
        int[] order = new int[count];
        for (int index = 0; index < count; index++)
        {
            order[index] = index;
        }

        Array.Sort(order, (left, right) => values[left].CompareTo(values[right]));
        double[] ranks = new double[count];
        int position = 0;
        while (position < count)
        {
            int end = position;
            while (end + 1 < count && values[order[end + 1]] == values[order[position]])
            {
                end++;
            }

            double rank = (position + end) / 2.0 + 1;
            for (int index = position; index <= end; index++)
            {
                ranks[order[index]] = rank;
            }

            position = end + 1;
        }

        return ranks;
    }

    int FindMaxDuty(List<CalibrationSample> samples, MetricKind kind, CalibrationOptions options, StringBuilder report)
    {
        if (kind == MetricKind.None)
        {
            report.AppendLine(L.F("метрика оборотов недоступна: рабочий максимум скорости {0} — безопасный предел, измеренный на AM02, требуется слуховая проверка", "tachometer metric unavailable: working speed maximum {0} is a safe limit measured on AM02, audible check required", SafeDutyLimit));
            _log.Info("калибровка: метрика оборотов недоступна, максимум скорости " + SafeDutyLimit + " взят как безопасный предел, нужна слуховая проверка");
            return SafeDutyLimit;
        }

        int minMax = Math.Max(options.RpmRiseThreshold, MinUsableMetricMax);
        int max = -1;
        int maxMetricDuty = -1;
        foreach (CalibrationSample sample in samples)
        {
            int value = MetricKinds.SampleValue(sample, kind);
            if (value > max || (value == max && (maxMetricDuty < 0 || sample.Duty < maxMetricDuty)))
            {
                max = value;
                maxMetricDuty = sample.Duty;
            }
        }

        if (max < minMax)
        {
            report.AppendLine(L.F("максимум метрики {0} ниже {1}: рабочий максимум скорости {2} — безопасный предел, требуется слуховая проверка", "metric maximum {0} is below {1}: working speed maximum {2} is a safe limit, audible check required", Describe(max), minMax, SafeDutyLimit));
            _log.Info("калибровка: максимум метрики ниже " + minMax + ", максимум скорости " + SafeDutyLimit + " взят как безопасный предел, нужна слуховая проверка");
            return SafeDutyLimit;
        }

        int threshold = (int)Math.Ceiling(max * options.MaxDutyFactor);
        bool thresholdMet = false;
        int maxDuty = -1;
        foreach (CalibrationSample sample in samples)
        {
            int value = MetricKinds.SampleValue(sample, kind);
            if (value >= 0 && value >= threshold && sample.Duty > maxDuty)
            {
                maxDuty = sample.Duty;
                thresholdMet = true;
            }
        }

        if (thresholdMet)
        {
            report.AppendLine(L.F("порог {0}% от максимума метрики: {1} (максимум {2})", "threshold {0}% of the metric maximum: {1} (maximum {2})", Math.Round(options.MaxDutyFactor * 100), threshold, max));
        }
        else
        {
            maxDuty = maxMetricDuty >= 0 ? maxMetricDuty : SafeDutyLimit;
            report.AppendLine(L.F("порог {0}% от максимума метрики не достигнут; взята ступень с максимальной метрикой: {1}", "threshold {0}% of the metric maximum not reached; the step with the highest metric is used: {1}", Math.Round(options.MaxDutyFactor * 100), maxDuty));
        }

        int clamped = Math.Clamp(maxDuty, SafeMinDuty, SafeMaxDuty);
        if (clamped != maxDuty)
        {
            report.AppendLine(L.F("максимум скорости ограничен безопасным диапазоном {0}..{1}: {2}", "speed maximum clamped to the safe {0}..{1} range: {2}", SafeMinDuty, SafeMaxDuty, clamped));
        }

        return clamped;
    }

    MachineModel BuildModel(MachineIdentity identity, int chipHigh, int chipLow, CalibrationOptions options, int tempReg, int dutyReg, MetricKind metric, int maxDuty, List<CalibrationSample> samples)
    {
        string product = string.IsNullOrWhiteSpace(identity.SystemProductName) ? identity.BaseBoardProduct : identity.SystemProductName;
        if (string.IsNullOrWhiteSpace(product))
        {
            product = "board";
        }

        string slug = Config.ProfileStore.Slug(product);
        MachineModel model = new()
        {
            Id = "cal-" + slug,
            Name = L.F("Калиброванная {0}", "Calibrated {0}", product),
            Match = new ModelMatch
            {
                SystemProductName = string.IsNullOrWhiteSpace(identity.SystemProductName) ? null : identity.SystemProductName,
                BaseBoardProduct = string.IsNullOrWhiteSpace(identity.BaseBoardProduct) ? null : identity.BaseBoardProduct,
                BiosVersion = string.IsNullOrWhiteSpace(identity.BiosVersion) ? null : identity.BiosVersion,
                ChipIdHigh = chipHigh,
                ChipIdLow = chipLow,
            },
            TempReg = tempReg,
            DutyReg = dutyReg,
            CapReg = ModelRegisters.NoRegister,
            CapValue = 0,
            LevelReg = ModelRegisters.LevelPrimary,
            LevelValue = LevelRegisterValue,
            Rpm = BuildRpm(metric),
            MinDuty = options.MinDuty,
            MaxDuty = maxDuty,
            KnownUnsafe = BuildUnsafe(samples, metric, maxDuty),
            DutyMap = BuildDutyMap(samples, metric),
            Notes = L.F("калибровка {0}, метрика {1}", "calibration {0}, metric {1}", DateTime.Now.ToString("yyyy-MM-dd"), MetricKinds.ToJson(metric)),
            Source = "calibration",
        };
        return model;
    }

    static RpmSpec BuildRpm(MetricKind metric)
    {
        if (MetricKinds.IsCounter(metric))
        {
            return new RpmSpec { Kind = "counter", HiAddr = MetricHigh(metric), LoAddr = MetricLow(metric), Divisor = MetricKinds.TachCounterDivisor };
        }

        if (!MetricKinds.IsAbsolute(metric))
        {
            return new RpmSpec { Kind = "regBe", HiAddr = 0x0298, LoAddr = 0x0299, Divisor = 1 };
        }

        return new RpmSpec { Kind = "regBe", HiAddr = MetricHigh(metric), LoAddr = MetricLow(metric), Divisor = 1 };
    }

    static int MetricHigh(MetricKind kind)
    {
        return kind switch
        {
            MetricKind.Be298 => 0x0298,
            MetricKind.Be181E => 0x181F,
            MetricKind.Be1820 => 0x1821,
            MetricKind.Be35 => 0x0035,
            MetricKind.Be181ECounter => 0x181F,
            _ => 0,
        };
    }

    static int MetricLow(MetricKind kind)
    {
        return kind switch
        {
            MetricKind.Be298 => 0x0299,
            MetricKind.Be181E => 0x181E,
            MetricKind.Be1820 => 0x1820,
            MetricKind.Be35 => 0x0036,
            MetricKind.Be181ECounter => 0x181E,
            _ => 0,
        };
    }

    static List<int> BuildUnsafe(List<CalibrationSample> samples, MetricKind kind, int maxDuty)
    {
        List<int> unsafeValues = new() { 200, 220, 255 };
        if (kind == MetricKind.None)
        {
            return unsafeValues;
        }

        int max = -1;
        foreach (CalibrationSample sample in samples)
        {
            max = Math.Max(max, MetricKinds.SampleValue(sample, kind));
        }

        if (max <= 0)
        {
            return unsafeValues;
        }

        foreach (CalibrationSample sample in samples)
        {
            int value = MetricKinds.SampleValue(sample, kind);
            if (sample.Duty > maxDuty && value >= 0 && value < max / 2)
            {
                unsafeValues.Add(sample.Duty);
            }
        }

        return unsafeValues;
    }

    static List<int[]> BuildDutyMap(List<CalibrationSample> samples, MetricKind kind)
    {
        List<int[]> map = new();
        if (kind == MetricKind.None)
        {
            return map;
        }

        foreach (CalibrationSample sample in samples)
        {
            int value = MetricKinds.SampleValue(sample, kind);
            if (value >= 0)
            {
                map.Add(new[] { sample.Duty, value });
            }
        }

        return map;
    }

    static int SweepPercent(int completed, int total)
    {
        if (total <= 0)
        {
            return 12;
        }

        int percent = 12 + 80 * completed / total;
        return Math.Clamp(percent, 12, 92);
    }

    static string Describe(int value)
    {
        return value >= 0 ? value.ToString() : L.T("нет данных", "no data");
    }

    bool Stopped(CancellationToken token)
    {
        return _aborted || token.IsCancellationRequested;
    }

    bool Sleep(CancellationToken token, int milliseconds)
    {
        int left = milliseconds;
        while (left > 0)
        {
            if (Stopped(token))
            {
                return false;
            }

            int slice = Math.Min(50, left);
            Thread.Sleep(slice);
            left -= slice;
        }

        return !Stopped(token);
    }

    static CalibrationResult Fail(CalibrationResult result, StringBuilder report, string error)
    {
        result.Success = false;
        result.Error = error;
        report.AppendLine(L.F("ошибка: {0}", "error: {0}", error));
        return result;
    }

    CalibrationResult Cancel(CalibrationResult result, StringBuilder report)
    {
        result.Success = false;
        result.Cancelled = true;
        result.Error = _aborted ? L.T("остановлено", "stopped") : L.T("отменено", "cancelled");
        report.AppendLine(_aborted ? L.T("калибровка остановлена пользователем (Abort)", "calibration stopped by the user (Abort)") : L.T("калибровка отменена пользователем", "calibration cancelled by the user"));
        return result;
    }

    enum HoldStatus
    {
        Ok,
        TempAbort,
        Fault,
        Cancelled,
    }

    readonly struct HoldResult
    {
        HoldResult(HoldStatus status, Sample value, int temp)
        {
            Status = status;
            Value = value;
            Temp = temp;
        }

        public HoldStatus Status { get; }
        public Sample Value { get; }
        public int Temp { get; }

        public static HoldResult Ok(Sample value)
        {
            return new HoldResult(HoldStatus.Ok, value, value.Temp);
        }

        public static HoldResult TempAbort(int temp)
        {
            return new HoldResult(HoldStatus.TempAbort, default, temp);
        }

        public static HoldResult Fault()
        {
            return new HoldResult(HoldStatus.Fault, default, 0);
        }

        public static HoldResult Cancelled()
        {
            return new HoldResult(HoldStatus.Cancelled, default, 0);
        }
    }

    readonly struct Sample
    {
        public Sample(int temp, int be298, int be181e, int be1820, int be35)
        {
            Temp = temp;
            Be298 = be298;
            Be181E = be181e;
            Be1820 = be1820;
            Be35 = be35;
        }

        public int Temp { get; }
        public int Be298 { get; }
        public int Be181E { get; }
        public int Be1820 { get; }
        public int Be35 { get; }
    }

    readonly struct MetricStat
    {
        public MetricStat(int max, int rising, double rho, int invalid, bool plausible)
        {
            Max = max;
            Rising = rising;
            Rho = rho;
            Invalid = invalid;
            Plausible = plausible;
        }

        public int Max { get; }
        public int Rising { get; }
        public double Rho { get; }
        public int Invalid { get; }
        public bool Plausible { get; }
    }

    sealed class ProgressSink
    {
        readonly Action<CalibrationProgress>? _sink;
        readonly CalibrationProgress _state = new() { Running = true, Stage = "idle" };

        public ProgressSink(Action<CalibrationProgress>? sink)
        {
            _sink = sink;
        }

        public void Report(string stage, string message, int percent, int duty = 0, int temp = 0, int step = 0, int total = 0, bool running = true)
        {
            _state.Running = running;
            _state.Stage = stage;
            _state.Message = message;
            _state.Percent = percent;
            _state.Duty = duty;
            _state.Temp = temp;
            _state.Step = step;
            _state.Total = total;
            _state.UpdatedTicks = Stopwatch.GetTimestamp();
            _sink?.Invoke(_state.Clone());
        }
    }

    sealed class EcSession
    {
        readonly IFanHardware _hardware;

        public EcSession(IFanHardware hardware)
        {
            _hardware = hardware;
        }

        public int ConsecutiveWriteFailures { get; private set; }
        public int ConsecutiveReadFailures { get; private set; }
        public int WriteFailures { get; private set; }
        public int ReadFailures { get; private set; }
        public int LastFaultAddress { get; private set; } = -1;

        public bool WriteFailed => ConsecutiveWriteFailures >= MaxConsecutiveFaults;
        public bool ReadFailed => ConsecutiveReadFailures >= MaxConsecutiveFaults;
        public bool Failed => WriteFailed || ReadFailed;

        public int Read(int address)
        {
            int value = _hardware.ReadRegister(address);
            if (value < 0)
            {
                ReadFailures++;
                ConsecutiveReadFailures++;
                LastFaultAddress = address;
            }
            else
            {
                ConsecutiveReadFailures = 0;
            }

            return value;
        }

        public bool Write(int address, int value)
        {
            bool ok = _hardware.WriteRegister(address, value);
            if (ok)
            {
                ConsecutiveWriteFailures = 0;
            }
            else
            {
                WriteFailures++;
                ConsecutiveWriteFailures++;
                LastFaultAddress = address;
            }

            return ok;
        }

        public int ReadRetry(int address, int attempts)
        {
            int value = -1;
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                value = Read(address);
                if (value >= 0 || ReadFailed)
                {
                    return value;
                }

                Thread.Sleep(RetryDelayMs);
            }

            return value;
        }

        public string FaultError()
        {
            if (WriteFailed)
            {
                return L.F("ec_error: три подряд ошибки записи в EC (0x{0})", "ec_error: three consecutive EC write failures (0x{0})", LastFaultAddress.ToString("X4"));
            }

            if (ReadFailed)
            {
                return L.F("ec_error: три подряд ошибки чтения из EC (0x{0})", "ec_error: three consecutive EC read failures (0x{0})", LastFaultAddress.ToString("X4"));
            }

            if (WriteFailures > 0)
            {
                return L.T("ec_error: запись в EC не удалась", "ec_error: EC write failed");
            }

            if (ReadFailures > 0)
            {
                return L.T("ec_error: чтение регистров EC не удалось", "ec_error: EC register read failed");
            }

            return "ec_error";
        }
    }
}
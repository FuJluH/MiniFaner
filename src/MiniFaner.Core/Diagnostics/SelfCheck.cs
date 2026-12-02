using System.Diagnostics;
using System.Globalization;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Hardware;
using MiniFaner.Core.Logging;
using MiniFaner.Core.Transport;

namespace MiniFaner.Core.Diagnostics;

public static class SelfCheck
{
    const int Interval = 100;
    const int MinDuty = 18;
    const int MaxDuty = 180;
    const int GuardTemp = 86;
    const int HardReleaseTemp = 95;

    public static int Run(TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(output);
        Stopwatch watch = Stopwatch.StartNew();
        Report report = new(output);
        output.WriteLine("Самопроверка MiniFaner без оборудования");
        output.WriteLine();
        RunSection(report, "интерполяция кривой", CheckCurve);
        RunSection(report, "гистерезис", CheckHysteresis);
        RunSection(report, "ограничение скорости", CheckSlew);
        RunSection(report, "зажимы скорости", CheckClamps);
        RunSection(report, "защита и восстановление", CheckGuard);
        RunSection(report, "восстановление после обрыва записи", CheckWriteRecovery);
        RunSection(report, "сглаживание и сырая температура", CheckRawTemperature);
        RunSection(report, "аварийный порог без защиты", CheckHardRelease);
        RunSection(report, "фиксированная защита", CheckFixedGuard);
        RunSection(report, "мгновенное применение ручного режима", CheckManualApply);
        RunSection(report, "остановка вентилятора", CheckFanStop);
        RunSection(report, "стоп: ручной режим и сбой записи", CheckFanStopSafety);
        RunSection(report, "модель AM02", CheckAm02);
        RunSection(report, "модель M5 Plus", CheckM5Plus);
        RunSection(report, "отсутствие PawnIO", CheckPawnFallback);
        output.WriteLine();
        bool ok = report.Failed == 0;
        string seconds = watch.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture);
        output.WriteLine("Итог: проверок " + report.Total + ", пройдено " + report.Passed + ", провалено " + report.Failed + ", время " + seconds + " с");
        output.WriteLine(ok ? "Самопроверка пройдена" : "Самопроверка не пройдена");
        output.Flush();
        return ok ? 0 : 1;
    }

    static void RunSection(Report report, string name, Action<Report> body)
    {
        try
        {
            body(report);
        }
        catch (Exception exception)
        {
            report.Fail(name, exception);
        }
    }

    static void CheckCurve(Report report)
    {
        List<CurvePoint> curve = new()
        {
            new(40, 0.20),
            new(60, 0.40),
            new(80, 0.80),
        };
        CheckFraction(report, "середина 40-60 °C", curve, 50, 0.30);
        CheckFraction(report, "середина 60-80 °C", curve, 70, 0.60);
        CheckFraction(report, "точка кривой 60 °C", curve, 60, 0.40);
        CheckFraction(report, "за левым краем", curve, 10, 0.20);
        CheckFraction(report, "за правым краем", curve, 95, 0.80);
    }

    static void CheckFraction(Report report, string name, List<CurvePoint> curve, double temperature, double expected)
    {
        double actual = FanCurves.Evaluate(curve, temperature);
        report.Check(name, Math.Abs(actual - expected) <= 0.01, Format(actual) + ", ожидалось " + Format(expected));
    }

    static void CheckHysteresis(Report report)
    {
        using FakeEc ec = new();
        ec.Temp = 69;
        List<CurvePoint> curve = new()
        {
            new(0, 0.10),
            new(50, 0.30),
            new(70, 0.60),
            new(90, 0.90),
        };
        using FanEngine engine = StartEngine(ec, Profile(3, 0, curve));
        if (!WaitFor(() => ec.LastWrittenDuty >= 0, 3000))
        {
            report.Check("исходная цель", false, "движок не записал скорость");
            return;
        }

        Pause(500);
        int baseline = ec.LastWrittenDuty;
        ec.Temp = 70;
        Pause(700);
        int oneDegree = ec.LastWrittenDuty;
        ec.Temp = 73;
        bool changed = WaitFor(() => ec.LastWrittenDuty != oneDegree, 3000);
        int threeDegrees = ec.LastWrittenDuty;
        report.Check("цель на 69 °C", baseline > 0, "скорость " + baseline);
        report.Check("+1 °C цель не меняется", oneDegree == baseline, "было " + baseline + ", стало " + oneDegree);
        report.Check("+3 °C цель меняется", changed && threeDegrees != oneDegree, "было " + oneDegree + ", стало " + threeDegrees);
    }

    static void CheckSlew(Report report)
    {
        using FakeEc ec = new();
        ec.Temp = 10;
        List<CurvePoint> curve = new()
        {
            new(0, 0.10),
            new(100, 1.00),
        };
        using FanEngine engine = StartEngine(ec, Profile(3, 20, curve));
        if (!WaitFor(() => ec.LastWrittenDuty > 0, 3000))
        {
            report.Check("старт ограничения скорости", false, "движок не записал скорость");
            return;
        }

        Pause(400);
        int start = ec.LastWrittenDuty;
        int writesBefore = ec.WriteCount;
        ec.Temp = 16;
        Pause(1600);
        List<int> duties = DutyWrites(ec, writesBefore);
        int expected = ExpectedDuty(0, 0.10, 100, 1.00, 16, MaxDuty);
        int previous = start;
        int maxStep = 0;
        foreach (int duty in duties)
        {
            int step = Math.Abs(duty - previous);
            if (step > maxStep)
            {
                maxStep = step;
            }

            previous = duty;
        }

        int last = duties.Count > 0 ? duties[duties.Count - 1] : start;
        report.Check("шаг не больше 2 единиц за такт", duties.Count > 0 && maxStep <= 2, "записей " + duties.Count + ", максимальный шаг " + maxStep);
        report.Check("несколько шагов подряд", duties.Count >= 3, "записей " + duties.Count + ", старт " + start);
        report.Check("цель достигнута", Math.Abs(last - expected) <= 1, "последняя " + last + ", ожидалось " + expected);
    }

    static void CheckClamps(Report report)
    {
        using FakeEc ec = new();
        ec.Temp = 50;
        List<CurvePoint> high = new()
        {
            new(0, 1.00),
            new(100, 1.00),
        };
        using FanEngine engine = StartEngine(ec, Profile(0, 0, high));
        bool maxOk = WaitFor(() => ec.LastWrittenDuty == MaxDuty, 3000);
        bool noOver = true;
        foreach ((int address, int value) in ec.Writes)
        {
            if (address == ec.DutyRegister && value > MaxDuty)
            {
                noOver = false;
            }
        }

        report.Check("maxDuty равен 180", maxOk && noOver, "записано " + ec.LastWrittenDuty + ", выше предела " + (noOver ? "нет" : "есть"));
        List<CurvePoint> low = new()
        {
            new(0, 0.00),
            new(100, 0.00),
        };
        engine.ApplyProfile(Profile(0, 0, low));
        ec.Temp = 40;
        bool minOk = WaitFor(() => ec.LastWrittenDuty == MinDuty, 3000);
        report.Check("minDuty равен 18", minOk, "записано " + ec.LastWrittenDuty);
    }

    static void CheckGuard(Report report)
    {
        using FakeEc ec = new();
        ec.Temp = 60;
        List<CurvePoint> curve = new()
        {
            new(0, 0.20),
            new(100, 1.00),
        };
        using FanEngine engine = StartEngine(ec, Profile(3, 0, curve));
        if (!WaitFor(() => ec.LastWrittenDuty > 0, 3000))
        {
            report.Check("исходная скорость", false, "движок не записал скорость");
            return;
        }

        ec.Temp = GuardTemp;
        bool guarded = WaitFor(() => engine.Guarded && engine.Mode == FanMode.Auto, 3000);
        report.Check("86 °C переводит в «Авто»", guarded, "режим " + FanModes.ToRussian(engine.Mode) + ", защита " + (engine.Guarded ? "включена" : "выключена"));
        Pause(1100);
        int duty = ec.Read(FakeEc.DutyAddress);
        report.Check("скорость вернулась прошивке", duty == ec.FirmwareDuty, "прочитано " + duty + ", ожидалось " + ec.FirmwareDuty);
        ec.Temp = HardReleaseTemp;
        bool hard = WaitFor(() => engine.State.Reason == "hard_release", 3000);
        report.Check("95 °C снимает управление", hard, "признак " + (string.IsNullOrEmpty(engine.State.Reason) ? "нет" : engine.State.Reason));
        ec.Temp = 80;
        bool released = WaitFor(() => !engine.Guarded, 3000);
        report.Check("80 °C снимает защиту", released, "защита " + (engine.Guarded ? "включена" : "снята") + ", режим " + FanModes.ToRussian(engine.Mode));
    }

    static void CheckWriteRecovery(Report report)
    {
        using FakeEc ec = new();
        ec.Temp = 60;
        List<CurvePoint> curve = new()
        {
            new(0, 0.20),
            new(100, 1.00),
        };
        using FanEngine engine = StartEngine(ec, Profile(0, 0, curve));
        if (!WaitFor(() => ec.LastWrittenDuty > 0, 3000))
        {
            report.Check("исходная запись", false, "движок не записал скорость");
            return;
        }

        long iterations = engine.Iterations;
        int writes = ec.WriteCount;
        ec.FailWrites = true;
        bool cycles = WaitFor(() => engine.Iterations >= iterations + 3, 3000);
        bool failedThrice = WaitFor(() => engine.WriteFailures >= 3, 3000);
        bool alive = engine.IsRunning && engine.LastError != "engine_failed";
        report.Check("движок продолжает работать при обрыве записи", cycles && alive, "тактов " + (engine.Iterations - iterations) + ", поток " + (engine.IsRunning ? "работает" : "остановлен"));
        report.Check("сбои записи посчитаны", failedThrice, "сбоев " + engine.WriteFailures + ", ошибка " + (engine.LastError ?? "нет"));
        report.Check("обрыв записи не приводит к исключению", alive, "ошибка " + (engine.LastError ?? "нет"));
        bool handedOver = WaitFor(() => engine.Mode == FanMode.Auto, 3000);
        report.Check("три сбоя записи возвращают «Авто»", handedOver, "режим " + FanModes.ToRussian(engine.Mode) + ", сбоев " + engine.WriteFailures);

        ec.FailWrites = false;
        long goodBefore = engine.LastGoodWriteMs;
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(60);
        bool resumed = WaitFor(() => ec.WriteCount > writes && engine.WriteFailures == 0 && engine.LastGoodWriteMs > goodBefore, 3000);
        report.Check("запись возобновляется после снятия сбоя", resumed, "записей " + (ec.WriteCount - writes) + ", сбоев " + engine.WriteFailures + ", последняя удачная " + engine.LastGoodWriteMs + " мс");
    }

    static void CheckRawTemperature(Report report)
    {
        using FakeEc ec = new();
        ec.Temp = 60;
        List<CurvePoint> curve = new()
        {
            new(0, 0.20),
            new(100, 1.00),
        };
        EngineProfile profile = Profile(0, 0, curve);
        profile.TempSmoothingSamples = 6;
        profile.TempPollMs = EngineProfile.TempPollMin;
        using FanEngine engine = StartEngine(ec, profile);
        if (!WaitFor(() => engine.Iterations >= 10, 3000))
        {
            report.Check("сглаживание заполнено", false, "движок не выполнил такты");
            return;
        }

        EngineCycle? stable = engine.LatestCycle;
        bool filled = stable != null && Math.Abs(stable.SmoothedTemp - 60) < 1;
        report.Check("средняя температура заполнена на 60 °C", filled, stable == null ? "нет такта" : "средняя " + Format(stable.SmoothedTemp));

        ec.Temp = 90;
        bool guarded = WaitFor(() => GuardedCycle(engine, 90) != null, 2000);
        EngineCycle? transition = GuardedCycle(engine, 90);
        bool fromRaw = transition != null && transition.SmoothedTemp < GuardTemp;
        string detail = transition == null ? "нет такта защиты" : "сырая " + transition.RawTemp + " °C, средняя " + Format(transition.SmoothedTemp) + " °C при пороге " + GuardTemp + " °C";
        report.Check("скачок 60 -> 90 °C срабатывает по сырой температуре", guarded && fromRaw, detail);
        report.Check("защита по сырой температуре включает «Авто»", engine.Mode == FanMode.Auto, "режим " + FanModes.ToRussian(engine.Mode));
    }

    static void CheckHardRelease(Report report)
    {
        using FakeEc ec = new();
        ec.Temp = 60;
        List<CurvePoint> curve = new()
        {
            new(0, 0.20),
            new(100, 1.00),
        };
        using FanEngine engine = StartEngine(ec, Profile(0, 0, curve));
        if (!WaitFor(() => engine.Iterations >= 3 && !engine.Guarded, 3000))
        {
            report.Check("исходное состояние без защиты", false, "движок не готов");
            return;
        }

        ec.Temp = 95;
        bool hard = WaitFor(() => engine.State.Reason == "hard_release" && engine.Guarded, 3000);
        report.Check("скачок 60 -> 95 °C даёт hard_release", hard, "причина " + (string.IsNullOrEmpty(engine.State.Reason) ? "нет" : engine.State.Reason) + ", защита " + (engine.Guarded ? "включена" : "выключена"));
        report.Check("hard_release переводит в «Авто»", engine.Mode == FanMode.Auto, "режим " + FanModes.ToRussian(engine.Mode));
    }

    static void CheckFixedGuard(Report report)
    {
        using FakeEc ec = new();
        ec.Temp = 60;
        List<CurvePoint> curve = new()
        {
            new(0, 0.20),
            new(100, 1.00),
        };
        EngineProfile profile = Profile(0, 0, curve);
        profile.OnGuard = "fixed";
        using FanEngine engine = StartEngine(ec, profile);
        if (!WaitFor(() => ec.LastWrittenDuty > 0, 3000))
        {
            report.Check("исходная скорость", false, "движок не записал скорость");
            return;
        }

        ec.Temp = 88;
        bool guarded = WaitFor(() => engine.Guarded, 3000);
        bool hold = WaitFor(() => ec.LastWrittenDuty == MaxDuty, 3000);
        report.Check("88 °C при OnGuard=fixed включает защиту", guarded, "защита " + (engine.Guarded ? "включена" : "выключена"));
        report.Check("фиксированная защита держит maxDuty", hold && engine.Mode == FanMode.Manual, "скорость " + ec.LastWrittenDuty + ", режим " + FanModes.ToRussian(engine.Mode));
    }

    static void CheckManualApply(Report report)
    {
        using FakeEc ec = new();
        ec.Temp = 60;
        List<CurvePoint> curve = new()
        {
            new(0, 0.20),
            new(100, 1.00),
        };
        using FanEngine engine = StartEngine(ec, Profile(0, 20, curve));
        if (!WaitFor(() => ec.LastWrittenDuty > 0, 3000))
        {
            report.Check("исходная скорость", false, "движок не записал скорость");
            return;
        }

        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(40);
        if (!WaitFor(() => ec.LastWrittenDuty == 40, 1500))
        {
            report.Check("ручная скорость 40 установлена", false, "записано " + ec.LastWrittenDuty);
            return;
        }

        Pause(250);
        int from = ec.WriteCount;
        Stopwatch watch = Stopwatch.StartNew();
        engine.SetManualDuty(160);
        bool applied = WaitFor(() => ec.LastWrittenDuty == 160, 1500);
        watch.Stop();
        List<int> duties = DutyWrites(ec, from);
        bool instant = applied && duties.Contains(160);
        bool noRamp = true;
        foreach (int duty in duties)
        {
            if (duty != 40 && duty != 160)
            {
                noRamp = false;
            }
        }

        report.Check("ручная скорость применяется мгновенно", instant && noRamp, "за " + watch.ElapsedMilliseconds + " мс, записей " + duties.Count + ", промежуточных значений " + (noRamp ? "нет" : "есть"));
    }

    static void CheckFanStop(Report report)
    {
        List<CurvePoint> curve = new()
        {
            new(0, 0.20),
            new(100, 1.00),
        };

        using FakeEc stopEc = new();
        stopEc.Temp = 60;
        EngineProfile stopProfile = Profile(3, 20, curve);
        stopProfile.FanStop = new EngineProfile.FanStopSettings { Enabled = true, TempC = 57, HystC = 3, StartDuty = 30 };
        using FanEngine stopEngine = StartEngine(stopEc, stopProfile);
        if (!WaitFor(() => stopEngine.Iterations >= 3, 3000))
        {
            report.Check("стоп: движок выполнил такты", false, "нет тактов");
            return;
        }

        stopEc.Temp = 54;
        bool stopped = WaitFor(() => stopEngine.StopActive && stopEc.LastWrittenDuty == 0, 3000);
        int stopFrom = stopEc.WriteCount;
        Pause(2200);
        int zeros = ZeroWrites(stopEc, stopFrom);
        report.Check("54 °C останавливает вентилятор", stopped, "стоп " + (stopEngine.StopActive ? "включён" : "выключен") + ", скорость " + stopEc.LastWrittenDuty);
        int zeroLimit = 2200 / Interval + 6;
        report.Check("в стопе ноль удерживается перезаписью", stopped && stopEc.LastWrittenDuty == 0 && zeros >= 1 && zeros <= zeroLimit, "нулевых записей " + zeros + " за 2200 мс, предел " + zeroLimit);

        using FakeEc noiseEc = new();
        noiseEc.Temp = 60;
        EngineProfile noiseProfile = Profile(3, 20, curve);
        noiseProfile.FanStop = new EngineProfile.FanStopSettings { Enabled = true, TempC = 58, HystC = 3, StartDuty = 30 };
        using FanEngine noiseEngine = StartEngine(noiseEc, noiseProfile);
        if (!WaitFor(() => noiseEngine.Iterations >= 3, 3000))
        {
            report.Check("стоп: шум у порога", false, "нет тактов");
            return;
        }

        noiseEc.Temp = 55;
        bool noiseEntered = WaitFor(() => noiseEngine.StopActive, 3000);
        long entries = noiseEngine.StopEntries;
        foreach (int temperature in new[] { 54, 56, 55, 54 })
        {
            noiseEc.Temp = temperature;
            Pause(200);
        }

        bool noiseStable = noiseEngine.StopActive && noiseEngine.StopEntries == entries && entries == 1;
        report.Check("шум ±1 °C у порога не переключает стоп", noiseEntered && noiseStable, "входов " + noiseEngine.StopEntries + ", стоп " + (noiseEngine.StopActive ? "включён" : "выключен"));

        using FakeEc exitEc = new();
        exitEc.Temp = 50;
        EngineProfile exitProfile = Profile(3, 20, curve);
        exitProfile.FanStop = new EngineProfile.FanStopSettings { Enabled = true, TempC = 55, HystC = 3, StartDuty = 30 };
        using FanEngine exitEngine = StartEngine(exitEc, exitProfile);
        bool enteredAtFifty = WaitFor(() => exitEngine.StopActive && exitEc.LastWrittenDuty == 0, 3000);
        int exitFrom = exitEc.WriteCount;
        exitEc.Temp = 55;
        bool exited = WaitFor(() => !exitEngine.StopActive && exitEc.LastWrittenDuty != 0, 3000);
        List<int> exitDuties = DutyWrites(exitEc, exitFrom);
        int startIndex = exitDuties.FindIndex(value => value != 0);
        int firstDuty = startIndex >= 0 ? exitDuties[startIndex] : -1;
        report.Check("55 °C снимают стоп", enteredAtFifty && exited, "стоп " + (exitEngine.StopActive ? "включён" : "выключен") + ", записей " + exitDuties.Count);
        report.Check("после стопа сразу пишется скорость кривой", firstDuty > 0 && firstDuty != 30, "первая скорость " + firstDuty + ", стартовая скорость 30 не применяется");
        Pause(600);
        report.Check("выход из стопа без выдержки стартовой скорости", exitEc.LastWrittenDuty == firstDuty, "скорость " + exitEc.LastWrittenDuty + ", первая " + firstDuty);

        using FakeEc guardEc = new();
        guardEc.Temp = 50;
        EngineProfile guardProfile = Profile(3, 20, curve);
        guardProfile.FanStop = new EngineProfile.FanStopSettings { Enabled = true, TempC = 55, HystC = 3, StartDuty = 30 };
        using FanEngine guardEngine = StartEngine(guardEc, guardProfile);
        bool guardStopped = WaitFor(() => guardEngine.StopActive, 3000);
        guardEc.Temp = GuardTemp;
        bool guardCleared = WaitFor(() => !guardEngine.StopActive && guardEngine.Guarded, 3000);
        report.Check("86 °C снимает стоп через защиту", guardStopped && guardCleared && guardEngine.StopExitGuard >= 1, "снятий защитой " + guardEngine.StopExitGuard + ", стоп " + (guardEngine.StopActive ? "включён" : "выключен"));
    }

    static void CheckFanStopSafety(Report report)
    {
        List<CurvePoint> curve = new()
        {
            new(0, 0.20),
            new(100, 1.00),
        };

        using FakeEc manualEc = new();
        manualEc.Temp = 60;
        EngineProfile manualProfile = Profile(3, 20, curve);
        manualProfile.FanStop = new EngineProfile.FanStopSettings { Enabled = true, TempC = 55, HystC = 3, StartDuty = 30 };
        using FanEngine manualEngine = StartEngine(manualEc, manualProfile);
        if (!WaitFor(() => manualEc.LastWrittenDuty > 0, 3000))
        {
            report.Check("стоп: ручной режим", false, "движок не записал скорость");
            return;
        }

        manualEngine.SetMode(FanMode.Manual);
        manualEngine.SetManualDuty(50);
        bool manualSet = WaitFor(() => manualEc.LastWrittenDuty == 50, 1500);
        int manualFrom = manualEc.WriteCount;
        manualEc.Temp = 40;
        Pause(600);
        int manualZeros = ZeroWrites(manualEc, manualFrom);
        report.Check("ручной режим не пишет 0", manualSet && !manualEngine.StopActive && manualZeros == 0 && manualEc.LastWrittenDuty == 50, "нулевых записей " + manualZeros + ", скорость " + manualEc.LastWrittenDuty + ", стоп " + (manualEngine.StopActive ? "включён" : "выключен"));

        using FakeEc failEc = new();
        failEc.Temp = 50;
        EngineProfile failProfile = Profile(3, 20, curve);
        failProfile.FanStop = new EngineProfile.FanStopSettings { Enabled = true, TempC = 55, HystC = 3, StartDuty = 30 };
        using FanEngine failEngine = StartEngine(failEc, failProfile);
        bool failStopped = WaitFor(() => failEngine.StopActive, 3000);
        failEc.FailWrites = true;
        bool failExit = WaitFor(() => !failEngine.StopActive && failEngine.Mode == FanMode.Auto && failEngine.LastError == "STOP_WRITE_FAIL", 4000);
        report.Check("3 сбоя записи нуля снимают стоп", failStopped && failExit && failEngine.StopExitWriteFail >= 1, "причина " + (failEngine.LastError ?? "нет") + ", режим " + FanModes.ToRussian(failEngine.Mode) + ", снятий " + failEngine.StopExitWriteFail);
    }

    static int ZeroWrites(FakeEc ec, int from)
    {
        int count = 0;
        foreach (int duty in DutyWrites(ec, from))
        {
            if (duty == 0)
            {
                count++;
            }
        }

        return count;
    }

    static void CheckAm02(Report report)
    {
        CheckMachine(report, ModelCatalog.CreateAm02(), "AM02");
    }

    static void CheckM5Plus(Report report)
    {
        CheckMachine(report, ModelCatalog.CreateM5Plus(), "M5 Plus");
    }

    static void CheckMachine(Report report, MachineModel model, string label)
    {
        using FakeEc ec = new();
        ec.Temp = 60;
        List<CurvePoint> curve = new()
        {
            new(0, 0.20),
            new(100, 1.00),
        };
        using FanEngine engine = StartEngine(ec, Profile(0, 0, curve), model);
        bool duty = WaitFor(() => ec.LastWrittenDuty > 0, 3000);
        int written = ec.LastWrittenDuty;
        int readback = ec.Read(FakeEc.DutyAddress);
        bool liveOnly = true;
        bool capWrite = false;
        foreach ((int address, _) in ec.Writes)
        {
            if (address == FakeEc.ShadowAddress)
            {
                liveOnly = false;
            }

            if (address == FakeEc.CapAddress)
            {
                capWrite = true;
            }
        }

        bool rpm = WaitFor(() => engine.State.Ready && engine.State.Rpm > 0, 3000);
        bool stateReadback = WaitFor(() => engine.State.Duty == written, 2000);
        Pause(1000);
        int samples = 0;
        int matches = 0;
        for (int index = 0; index < 6; index++)
        {
            samples++;
            if (ec.Read(FakeEc.DutyAddress) == ec.LastWrittenDuty && ec.LastWrittenDuty != ec.FirmwareDuty)
            {
                matches++;
            }

            Pause(200);
        }

        int heldDuty = ec.LastWrittenDuty;
        bool held = matches >= samples - 1 && heldDuty != ec.FirmwareDuty && heldDuty > 0;
        bool corrected = engine.DutyCorrections > 0 && engine.DutyMismatches >= engine.DutyCorrections;
        string verdict = engine.ReadbackVerdict;
        bool degraded = verdict == "stale" || verdict == "echo" || verdict == "reclaim";
        int expectedRpm = ExpectedRpm(model, written);
        int rpmBand = Math.Max(300, expectedRpm * 12 / 100);
        bool rpmProves = expectedRpm > 0 && engine.State.Rpm > 0 && Math.Abs(engine.State.Rpm - expectedRpm) <= rpmBand;
        bool recordingProves = held && corrected && verdict == "live";
        report.Check(label + ": скорость пишется в 0x1805", duty && liveOnly && !capWrite, "записано " + written + ", в 0x1807 " + (liveOnly ? "не писали" : "писали") + ", в 0x1801 " + (capWrite ? "писали" : "не писали"));
        report.Check(label + ": чтение 0x1805 совпадает с записью", written > 0 && readback == written && stateReadback, "записано " + written + ", прочитано " + readback + ", в состоянии " + engine.State.Duty);
        string holdDetail = "скорость " + heldDuty + ", совпадений чтения " + matches + " из " + samples + ", коррекций " + engine.DutyCorrections + ", расхождений " + engine.DutyMismatches + ", обратное чтение " + verdict + ", обороты " + engine.State.Rpm + " при ожидании " + expectedRpm + " ± " + rpmBand;
        if (recordingProves || rpmProves)
        {
            report.Check(label + ": скорость 0x1805 удерживается коррекцией", true, holdDetail);
        }
        else if (degraded)
        {
            report.Degraded(label + ": скорость 0x1805 удерживается коррекцией", holdDetail);
        }
        else
        {
            report.Check(label + ": скорость 0x1805 удерживается коррекцией", false, holdDetail);
        }
        report.Check(label + ": тахометр 0x0298:0x0299, Rpm > 0", rpm && ec.Read(FakeEc.RpmHighAddress) > 0 && engine.Model.HasTachometer, "rpm " + engine.State.Rpm);
    }

    static EngineCycle? GuardedCycle(FanEngine engine, int rawTemp)
    {
        foreach (EngineCycle cycle in engine.RecentCycles)
        {
            if (cycle.Guard && cycle.RawTemp == rawTemp)
            {
                return cycle;
            }
        }

        return null;
    }

    static void CheckPawnFallback(Report report)
    {
        string missing = Path.Combine(Path.GetTempPath(), "minifaner-selfcheck-" + Guid.NewGuid().ToString("N") + ".bin");
        using PawnTransport transport = new();
        string message = string.Empty;
        bool opened = true;
        try
        {
            opened = transport.Open(missing, out message);
        }
        catch (Exception exception)
        {
            message = exception.GetType().Name + ": " + exception.Message;
        }

        report.Check("нет модуля PawnIO: отказ без исключения", !opened && message.Length > 0, opened ? "неожиданный результат" : "ошибка " + message);
    }

    static EngineProfile Profile(int hysteresis, int slew, List<CurvePoint> curve)
    {
        return new EngineProfile
        {
            Name = "Самопроверка",
            Curve = curve,
            MinDuty = MinDuty,
            MaxDuty = MaxDuty,
            RewriteIntervalMs = Interval,
            TempPollMs = EngineProfile.TempPollMin,
            RpmPollMs = 500,
            GuardTemp = GuardTemp,
            HysteresisC = hysteresis,
            SlewLimitPerSec = slew,
            TempSmoothingSamples = 0,
            OnGuard = "auto",
        };
    }

    static FanEngine StartEngine(FakeEc ec, EngineProfile profile, MachineModel? model = null)
    {
        EngineLimits limits = new()
        {
            MinDuty = MinDuty,
            MaxDuty = EngineProfile.DutyMaxCeiling,
            HardReleaseTemp = HardReleaseTemp,
        };
        FanEngine engine = new(ec, model ?? ModelCatalog.CreateAm02(), NullLog.Instance, limits, profile);
        if (!engine.Start(out string error))
        {
            engine.Dispose();
            throw new InvalidOperationException("движок не запустился: " + error);
        }

        return engine;
    }

    static int ExpectedRpm(MachineModel model, int duty)
    {
        List<int[]> map = model.DutyMap;
        if (map.Count == 0 || duty < 0)
        {
            return -1;
        }

        int[] first = map[0];
        if (duty <= first[0])
        {
            return first[1];
        }

        int[] last = map[^1];
        if (duty >= last[0])
        {
            return last[1];
        }

        for (int i = 1; i < map.Count; i++)
        {
            int[] right = map[i];
            if (duty > right[0])
            {
                continue;
            }

            int[] left = map[i - 1];
            int span = right[0] - left[0];
            if (span <= 0)
            {
                return right[1];
            }

            double ratio = (double)(duty - left[0]) / span;
            return (int)Math.Round(left[1] + ((right[1] - left[1]) * ratio));
        }

        return last[1];
    }

    static int ExpectedDuty(double lowTemperature, double lowFraction, double highTemperature, double highFraction, double temperature, int maxDuty)
    {
        double span = highTemperature - lowTemperature;
        double fraction = span <= 0 ? lowFraction : lowFraction + (temperature - lowTemperature) / span * (highFraction - lowFraction);
        if (fraction < 0)
        {
            fraction = 0;
        }

        if (fraction > 1)
        {
            fraction = 1;
        }

        return (int)Math.Round(fraction * maxDuty, MidpointRounding.AwayFromZero);
    }

    static List<int> DutyWrites(FakeEc ec, int from)
    {
        List<int> duties = new();
        IReadOnlyList<(int Address, int Value)> writes = ec.Writes;
        for (int index = Math.Max(0, from); index < writes.Count; index++)
        {
            if (writes[index].Address == ec.DutyRegister)
            {
                duties.Add(writes[index].Value);
            }
        }

        return duties;
    }

    static bool WaitFor(Func<bool> predicate, int timeoutMs)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < timeoutMs)
        {
            if (predicate())
            {
                return true;
            }

            Thread.Sleep(20);
        }

        return predicate();
    }

    static void Pause(int milliseconds)
    {
        Thread.Sleep(milliseconds);
    }

    static string Format(double value)
    {
        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    sealed class Report
    {
        readonly TextWriter _output;
        int _passed;
        int _failed;

        public Report(TextWriter output)
        {
            _output = output;
        }

        public int Passed => _passed;

        public int Failed => _failed;

        public int Total => _passed + _failed;

        public void Check(string name, bool ok, string detail)
        {
            string suffix = string.IsNullOrEmpty(detail) ? string.Empty : ": " + detail;
            if (ok)
            {
                _passed++;
                _output.WriteLine("PASS  " + name + suffix);
                return;
            }

            _failed++;
            _output.WriteLine("FAIL  " + name + suffix);
        }

        public void Degraded(string name, string detail)
        {
            string suffix = string.IsNullOrEmpty(detail) ? string.Empty : ": " + detail;
            _failed++;
            _output.WriteLine("DEGRADED  " + name + suffix);
        }

        public void Fail(string name, Exception exception)
        {
            _failed++;
            _output.WriteLine("FAIL  " + name + ": исключение " + exception.GetType().Name + ": " + exception.Message);
        }
    }
}
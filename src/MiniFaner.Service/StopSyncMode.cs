using System.Diagnostics;
using MiniFaner.Core.Hardware;
using MiniFaner.Core.Localization;
using MiniFaner.Core.Setup;

namespace MiniFaner.Service;

internal static class StopSyncMode
{
    const int DefaultSeconds = 120;
    const int DefaultPollMs = 25;
    const int AuxIntervalMs = 20;
    const int GuardTemp = 80;
    const int GuardDuty = 74;
    const int SettleMs = 10000;
    const int MaxForeignLines = 20;
    const int MinPollMs = 5;
    const int MaxPollMs = 1000;

    sealed class ForeignEvent
    {
        public long At;
        public long PollDelta;
        public long WriteDelta;
        public int Value;
    }

    internal static int Run(string[] args)
    {
        if (!Environment.UserInteractive)
        {
            Console.WriteLine(L.T("stop-sync: нужен интерактивный сеанс, в службе режим не запускается", "stop-sync: an interactive session is required, the mode does not run inside the service"));
            return 1;
        }

        int seconds = DefaultSeconds;
        int pollMs = DefaultPollMs;
        string modelId = string.Empty;
        for (int index = 0; index < args.Length; index++)
        {
            string token = args[index].Trim();
            if (token.Length == 0 || token.Equals("--stop-sync", StringComparison.OrdinalIgnoreCase) || token.Equals("stop-sync", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (token.Equals("--hold", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine(L.T("stop-sync: ключ --hold больше не поддерживается, шина EC берётся на каждую транзакцию", "stop-sync: --hold is no longer supported, the EC bus is taken per transaction"));
                continue;
            }

            if (int.TryParse(token, out int positional))
            {
                seconds = positional;
                continue;
            }

            if (token.Equals("--seconds", StringComparison.OrdinalIgnoreCase) || token.Equals("--poll", StringComparison.OrdinalIgnoreCase) || token.Equals("--model", StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 >= args.Length)
                {
                    return Usage("missing value for " + token);
                }

                string argument = args[index + 1].Trim();
                index++;
                if (token.Equals("--model", StringComparison.OrdinalIgnoreCase))
                {
                    modelId = argument;
                    continue;
                }

                if (!int.TryParse(argument, out int number))
                {
                    return Usage("bad value for " + token + ": " + argument);
                }

                if (token.Equals("--seconds", StringComparison.OrdinalIgnoreCase))
                {
                    seconds = number;
                }
                else
                {
                    pollMs = number;
                }

                continue;
            }

            if (token.StartsWith("--seconds=", StringComparison.OrdinalIgnoreCase) || token.StartsWith("--poll=", StringComparison.OrdinalIgnoreCase))
            {
                int split = token.IndexOf('=');
                string name = token.Substring(0, split);
                string argument = token.Substring(split + 1).Trim();
                if (!int.TryParse(argument, out int number))
                {
                    return Usage("bad value for " + name + ": " + argument);
                }

                if (name.Equals("--seconds", StringComparison.OrdinalIgnoreCase))
                {
                    seconds = number;
                }
                else
                {
                    pollMs = number;
                }

                continue;
            }

            return Usage("unknown argument: " + token);
        }

        seconds = Math.Clamp(seconds, 5, 3600);
        pollMs = Math.Clamp(pollMs, MinPollMs, MaxPollMs);
        ServiceSnapshot service = ServiceControl.Query();
        if (service.Running)
        {
            Console.WriteLine("service MiniFanerSvc is running, stop it first: net stop MiniFanerSvc");
            return 1;
        }

        string? modulePath = ModuleLocator.Find();
        if (string.IsNullOrEmpty(modulePath))
        {
            Console.WriteLine("LpcIO.bin not found: " + ModuleLocator.LastError);
            return 3;
        }

        EcController controller = new();
        try
        {
            if (!controller.Open(modulePath, out string openError))
            {
                Console.WriteLine("PawnIO open failed: " + openError);
                return 3;
            }

            if (!controller.EnterConfig(out string configError))
            {
                Console.WriteLine("EC config entry failed: " + configError);
                return 3;
            }

            MachineModel? model = ResolveModel(controller, modelId);
            if (model == null)
            {
                Console.WriteLine("model not recognised: run again with --model am02 or --model m5plus");
                return 4;
            }

            Console.WriteLine("stop-sync: model=" + model.Id + " chip=0x" + controller.ChipId.ToString("X4") + " duty=0x" + model.DutyReg.ToString("X4") + " temp=0x" + model.TempReg.ToString("X4") + " rpm=" + (model.HasTachometer ? "0x" + model.Rpm.HiAddr.ToString("X4") + "/0x" + model.Rpm.LoAddr.ToString("X4") : "none") + " module=" + modulePath);
            Console.WriteLine("stop-sync: seconds=" + seconds + " poll=" + pollMs + " aux=" + AuxIntervalMs + " guard=" + GuardTemp + "->" + GuardDuty);
            RunLoop(controller, model, seconds, pollMs);
            return 0;
        }
        finally
        {
            controller.Dispose();
        }
    }

    static MachineModel? ResolveModel(EcController controller, string modelId)
    {
        ModelCatalog catalog = ModelCatalog.CreateDefault();
        if (!string.IsNullOrWhiteSpace(modelId))
        {
            return catalog.Find(modelId);
        }

        MachineIdentity identity = MachineIdentity.Read();
        DetectionResult detection = ModelDetector.Detect(catalog, identity, controller.ChipId);
        return detection.Model;
    }

    static void RunLoop(EcController controller, MachineModel model, int seconds, int pollMs)
    {
        Stopwatch clock = Stopwatch.StartNew();
        long endMs = seconds * 1000L;
        long nextDuty = 0;
        long nextAux = 0;
        long lastDutyPoll = -1;
        int writes = 0;
        int mismatch = 0;
        long foreignUpper = 0;
        int rpmSettledMax = 0;
        int spinSamples = 0;
        int dutyPolls = 0;
        int auxPolls = 0;
        int guardTemp = -1;
        List<ForeignEvent> foreign = new();
        while (true)
        {
            long now = clock.ElapsedMilliseconds;
            if (now >= endMs)
            {
                break;
            }

            if (now >= nextDuty)
            {
                long pollDelta = lastDutyPoll >= 0 ? now - lastDutyPoll : pollMs;
                int value = controller.ReadRegister(model.DutyReg);
                dutyPolls++;
                lastDutyPoll = clock.ElapsedMilliseconds;
                if (value != 0)
                {
                    long writeStarted = clock.ElapsedMilliseconds;
                    bool ok = controller.WriteRegister(model.DutyReg, 0);
                    long writeDelta = clock.ElapsedMilliseconds - writeStarted;
                    if (ok)
                    {
                        writes++;
                    }

                    mismatch++;
                    foreignUpper += pollMs;
                    if (foreign.Count < MaxForeignLines)
                    {
                        foreign.Add(new ForeignEvent { At = now, PollDelta = pollDelta, WriteDelta = writeDelta, Value = value });
                    }
                }

                nextDuty += pollMs;
                if (nextDuty <= now)
                {
                    nextDuty = now + pollMs;
                }
            }

            if (now >= nextAux)
            {
                int temp = controller.ReadRegister(model.TempReg);
                int rpm = model.HasTachometer ? model.Rpm.Decode(controller.ReadRegister(model.Rpm.HiAddr), controller.ReadRegister(model.Rpm.LoAddr)) : -1;
                auxPolls++;
                if (temp >= GuardTemp)
                {
                    guardTemp = temp;
                    controller.WriteRegister(model.DutyReg, GuardDuty);
                    break;
                }

                if (now >= SettleMs)
                {
                    if (rpm > rpmSettledMax)
                    {
                        rpmSettledMax = rpm;
                    }

                    if (rpm > 0)
                    {
                        spinSamples++;
                    }
                }

                nextAux += AuxIntervalMs;
                if (nextAux <= now)
                {
                    nextAux = now + AuxIntervalMs;
                }
            }

            Thread.SpinWait(50);
        }

        Console.WriteLine("RESULT writes=" + writes + " mismatch=" + mismatch + " foreignUpperMs=" + foreignUpper + " rpmSettledMax=" + rpmSettledMax + " spinSamples=" + spinSamples);
        foreach (ForeignEvent item in foreign)
        {
            Console.WriteLine("t=" + item.At + " pollDelta=" + item.PollDelta + " writeDelta=" + item.WriteDelta + " value=" + item.Value);
        }

        if (guardTemp >= 0)
        {
            Console.WriteLine("GUARD temp=" + guardTemp + " wrote=" + GuardDuty);
        }

        Console.WriteLine("POLLS duty=" + dutyPolls + " aux=" + auxPolls + " elapsed=" + clock.ElapsedMilliseconds + " ms");
    }

    static int Usage(string error)
    {
        Console.WriteLine("stop-sync: " + error);
        Console.WriteLine("usage: MiniFanerSvc.exe --stop-sync [seconds] [--poll 25] [--model am02|m5plus]");
        return 2;
    }
}

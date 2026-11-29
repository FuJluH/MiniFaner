using System.Buffers;
using System.Text.Json;
using MiniFaner.Core.Config;
using MiniFaner.Core.Engine;

namespace MiniFaner.Core.Ipc;

public static class IpcCodec
{
    public static bool TryParseRequest(string line, out IpcRequest? request, out string error)
    {
        request = null;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(line))
        {
            error = "empty";
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "object_expected";
                return false;
            }

            long id = 0;
            if (root.TryGetProperty("id", out JsonElement idValue) && idValue.ValueKind == JsonValueKind.Number)
            {
                idValue.TryGetInt64(out id);
            }

            string cmd = string.Empty;
            if (root.TryGetProperty("cmd", out JsonElement cmdValue) && cmdValue.ValueKind == JsonValueKind.String)
            {
                cmd = (cmdValue.GetString() ?? string.Empty).Trim();
            }

            if (cmd.Length == 0)
            {
                error = "cmd_required";
                return false;
            }

            request = new IpcRequest { Id = id, Cmd = cmd, Body = root.Clone() };
            return true;
        }
        catch (JsonException ex)
        {
            error = "json: " + ex.Message;
            return false;
        }
    }

    public static string Serialize(IpcResponse response)
    {
        ArrayBufferWriter<byte> buffer = new(512);
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("id", response.Id);
            writer.WriteBoolean("ok", response.Ok);
            if (!response.Ok)
            {
                writer.WriteStartObject("error");
                writer.WriteString("code", response.ErrorCode ?? IpcErrorCodes.BadParam);
                writer.WriteString("message", response.ErrorMessage ?? string.Empty);
                writer.WriteEndObject();
            }

            if (response.State != null)
            {
                writer.WritePropertyName("state");
                WriteState(writer, response.State);
            }

            if (response.Profiles != null)
            {
                writer.WritePropertyName("profiles");
                writer.WriteStartArray();
                foreach (EngineProfile profile in response.Profiles)
                {
                    JsonSerializer.Serialize(writer, profile, ConfigStore.JsonOptions);
                }

                writer.WriteEndArray();
            }

            if (response.Config != null)
            {
                writer.WritePropertyName("config");
                JsonSerializer.Serialize(writer, response.Config, ConfigStore.JsonOptions);
            }

            if (response.Calibration != null)
            {
                writer.WritePropertyName("calibration");
                WriteCalibration(writer, response.Calibration);
            }

            if (!string.IsNullOrEmpty(response.Message))
            {
                writer.WriteString("message", response.Message);
            }

            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public static void WriteState(Utf8JsonWriter writer, FanState state)
    {
        writer.WriteStartObject();
        writer.WriteBoolean("ready", state.Ready);
        writer.WriteBoolean("supported", state.Supported);
        if (!string.IsNullOrEmpty(state.ModelId))
        {
            writer.WriteString("model", state.ModelId);
        }

        WriteOptionalInt(writer, "temp", state.Temp);
        WriteOptionalInt(writer, "rpm", state.Rpm);
        WriteOptionalInt(writer, "duty", state.Duty);
        WriteOptionalInt(writer, "readbackDuty", state.ReadbackDuty);
        if (!string.IsNullOrEmpty(state.HoldMode))
        {
            writer.WriteString("holdMode", state.HoldMode);
        }

        if (state.HoldPollMs >= 0)
        {
            writer.WriteNumber("holdPollMs", state.HoldPollMs);
        }

        writer.WriteNumber("dutyCorrections", state.DutyCorrections);
        writer.WriteNumber("dutyMismatches", state.DutyMismatches);
        writer.WriteNumber("stopCorrections", state.StopCorrections);
        writer.WriteBoolean("timerHighResolution", state.TimerHighResolution);
        writer.WriteNumber("missedDeadlines", state.MissedDeadlines);
        writer.WriteNumber("correctionLatencyAverageMs", state.CorrectionLatencyAverageMs);
        writer.WriteNumber("correctionLatencyMaxMs", state.CorrectionLatencyMaxMs);
        writer.WriteNumber("dutyQuantum", state.DutyQuantum);
        writer.WriteNumber("dutyQuantumSuppressed", state.DutyQuantumSuppressed);
        if (!string.IsNullOrEmpty(state.ReadbackVerdict))
        {
            writer.WriteString("readbackVerdict", state.ReadbackVerdict);
        }

        writer.WriteNumber("dutyReassertions", state.DutyReassertions);
        writer.WriteNumber("rpmLosses", state.RpmLosses);
        writer.WriteNumber("readbackForeign", state.ReadbackForeign);
        writer.WriteNumber("reclaims", state.Reclaims);
        writer.WriteNumber("reclaimPeriodMs", state.ReclaimPeriodMs);
        writer.WriteString("mode", FanModes.ToJson(state.Mode));
        writer.WriteString("profile", state.Profile);
        writer.WriteString("source", state.Source);
        writer.WriteBoolean("guard", state.Guard);
        writer.WriteBoolean("stop", state.Stop);
        writer.WriteNumber("stopLimitC", state.StopLimitC);
        writer.WriteNumber("uptimeSec", state.UptimeSec);
        if (!string.IsNullOrEmpty(state.Error))
        {
            writer.WriteString("error", state.Error);
        }

        if (!string.IsNullOrEmpty(state.Reason))
        {
            writer.WriteString("reason", state.Reason);
        }

        writer.WriteEndObject();
    }

    public static void WriteCalibration(Utf8JsonWriter writer, CalibrationStatus status)
    {
        writer.WriteStartObject();
        writer.WriteBoolean("running", status.Running);
        writer.WriteString("stage", status.Stage);
        writer.WriteString("message", status.Message);
        writer.WriteNumber("duty", status.Duty);
        writer.WriteNumber("temp", status.Temp);
        writer.WriteNumber("step", status.Step);
        writer.WriteNumber("total", status.Total);
        writer.WriteNumber("percent", status.Percent);
        writer.WriteBoolean("finished", status.Finished);
        writer.WriteBoolean("success", status.Success);
        writer.WriteBoolean("cancelled", status.Cancelled);
        if (!string.IsNullOrEmpty(status.Error))
        {
            writer.WriteString("error", status.Error);
        }

        if (!string.IsNullOrEmpty(status.Report))
        {
            writer.WriteString("report", status.Report);
        }

        if (!string.IsNullOrEmpty(status.ModelId))
        {
            writer.WriteString("modelId", status.ModelId);
        }

        if (!string.IsNullOrEmpty(status.ModelName))
        {
            writer.WriteString("modelName", status.ModelName);
        }

        if (!string.IsNullOrEmpty(status.ModelPath))
        {
            writer.WriteString("modelPath", status.ModelPath);
        }

        writer.WriteEndObject();
    }

    public static CalibrationStatus ParseCalibration(JsonElement element)
    {
        CalibrationStatus status = new();
        if (element.ValueKind != JsonValueKind.Object)
        {
            return status;
        }

        status.Running = ReadBool(element, "running");
        status.Stage = ReadString(element, "stage", "idle");
        status.Message = ReadString(element, "message");
        status.Duty = ReadInt(element, "duty");
        status.Temp = ReadInt(element, "temp");
        status.Step = ReadInt(element, "step");
        status.Total = ReadInt(element, "total");
        status.Percent = ReadInt(element, "percent");
        status.Finished = ReadBool(element, "finished");
        status.Success = ReadBool(element, "success");
        status.Cancelled = ReadBool(element, "cancelled");
        status.Error = ReadString(element, "error");
        status.Report = ReadString(element, "report");
        status.ModelId = ReadString(element, "modelId");
        status.ModelName = ReadString(element, "modelName");
        status.ModelPath = ReadString(element, "modelPath");
        return status;
    }

    static void WriteOptionalInt(Utf8JsonWriter writer, string name, int value)
    {
        if (value < 0)
        {
            writer.WriteNull(name);
            return;
        }

        writer.WriteNumber(name, value);
    }

    public static FanState ParseState(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return FanState.Empty;
        }

        FanMode mode = FanMode.Auto;
        if (element.TryGetProperty("mode", out JsonElement modeValue) && modeValue.ValueKind == JsonValueKind.String)
        {
            FanModes.TryParse(modeValue.GetString(), out mode);
        }

        return new FanState
        {
            Ready = ReadBool(element, "ready"),
            Supported = ReadBool(element, "supported", true),
            ModelId = ReadString(element, "model"),
            Temp = ReadInt(element, "temp"),
            Rpm = ReadInt(element, "rpm"),
            Duty = ReadInt(element, "duty"),
            ReadbackDuty = ReadInt(element, "readbackDuty"),
            HoldMode = ReadString(element, "holdMode"),
            HoldPollMs = ReadInt(element, "holdPollMs"),
            DutyCorrections = ReadLong(element, "dutyCorrections"),
            DutyMismatches = ReadLong(element, "dutyMismatches"),
            StopCorrections = ReadLong(element, "stopCorrections"),
            TimerHighResolution = ReadBool(element, "timerHighResolution"),
            MissedDeadlines = ReadLong(element, "missedDeadlines"),
            CorrectionLatencyAverageMs = ReadDouble(element, "correctionLatencyAverageMs"),
            CorrectionLatencyMaxMs = ReadDouble(element, "correctionLatencyMaxMs"),
            DutyQuantum = ReadInt(element, "dutyQuantum"),
            DutyQuantumSuppressed = ReadLong(element, "dutyQuantumSuppressed"),
            ReadbackVerdict = ReadString(element, "readbackVerdict"),
            DutyReassertions = ReadLong(element, "dutyReassertions"),
            RpmLosses = ReadLong(element, "rpmLosses"),
            ReadbackForeign = ReadLong(element, "readbackForeign"),
            Reclaims = ReadLong(element, "reclaims"),
            ReclaimPeriodMs = ReadLong(element, "reclaimPeriodMs"),
            Mode = mode,
            Profile = ReadString(element, "profile"),
            Source = ReadString(element, "source", "firmware"),
            Guard = ReadBool(element, "guard"),
            Stop = ReadBool(element, "stop"),
            StopLimitC = ReadInt(element, "stopLimitC"),
            UptimeSec = ReadLong(element, "uptimeSec"),
            Error = element.TryGetProperty("error", out JsonElement errorValue) && errorValue.ValueKind == JsonValueKind.String ? errorValue.GetString() : null,
            Reason = ReadString(element, "reason"),
        };
    }

    public static string ReadString(JsonElement element, string name, string fallback = "")
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? fallback : fallback;
    }

    public static int ReadInt(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int parsed) ? parsed : -1;
    }

    public static long ReadLong(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long parsed) ? parsed : 0;
    }

    public static double ReadDouble(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double parsed) ? parsed : 0;
    }

    public static bool ReadBool(JsonElement element, string name, bool fallback = false)
    {
        if (!element.TryGetProperty(name, out JsonElement value))
        {
            return fallback;
        }

        if (value.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        if (value.ValueKind == JsonValueKind.False)
        {
            return false;
        }

        return fallback;
    }
}

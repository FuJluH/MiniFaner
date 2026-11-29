using System.Text.Json;
using MiniFaner.Core.Config;
using MiniFaner.Core.Engine;

namespace MiniFaner.Core.Ipc;

public sealed class IpcRequest
{
    public long Id { get; init; }
    public string Cmd { get; init; } = string.Empty;
    public JsonElement Body { get; init; }

    public bool TryGet(string name, out JsonElement value)
    {
        value = default;
        return Body.ValueKind == JsonValueKind.Object && Body.TryGetProperty(name, out value);
    }

    public string? GetString(string name)
    {
        if (!TryGet(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return value.GetString();
    }

    public int GetInt(string name, int fallback)
    {
        if (!TryGet(name, out JsonElement value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int parsed))
        {
            return fallback;
        }

        return parsed;
    }

    public bool GetBool(string name, bool fallback)
    {
        if (!TryGet(name, out JsonElement value))
        {
            return fallback;
        }

        return value.ValueKind == JsonValueKind.True || value.ValueKind == JsonValueKind.False ? value.GetBoolean() : fallback;
    }

    public JsonElement? GetObject(string name)
    {
        if (!TryGet(name, out JsonElement value) || value.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return value;
    }
}

public static class IpcErrorCodes
{
    public const string NotReady = "not_ready";
    public const string BadProfile = "bad_profile";
    public const string BadParam = "bad_param";
    public const string EcError = "ec_error";
    public const string Denied = "denied";
}

public sealed class CalibrationStatus
{
    public bool Running { get; set; }
    public string Stage { get; set; } = "idle";
    public string Message { get; set; } = string.Empty;
    public int Duty { get; set; }
    public int Temp { get; set; }
    public int Step { get; set; }
    public int Total { get; set; }
    public int Percent { get; set; }
    public bool Finished { get; set; }
    public bool Success { get; set; }
    public bool Cancelled { get; set; }
    public string Error { get; set; } = string.Empty;
    public string Report { get; set; } = string.Empty;
    public string ModelId { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public string ModelPath { get; set; } = string.Empty;

    public CalibrationStatus Clone()
    {
        return (CalibrationStatus)MemberwiseClone();
    }
}

public sealed class IpcResponse
{
    public long Id { get; init; }
    public bool Ok { get; init; } = true;
    public string? ErrorCode { get; init; }
    public string? ErrorMessage { get; init; }
    public FanState? State { get; init; }
    public List<EngineProfile>? Profiles { get; init; }
    public AppConfig? Config { get; init; }
    public CalibrationStatus? Calibration { get; init; }
    public string? Message { get; init; }

    public static IpcResponse Success(long id, FanState state, string? message = null)
    {
        return new IpcResponse { Id = id, State = state, Message = message };
    }

    public static IpcResponse WithProfiles(long id, List<EngineProfile> profiles)
    {
        return new IpcResponse { Id = id, Profiles = profiles };
    }

    public static IpcResponse WithConfig(long id, AppConfig config)
    {
        return new IpcResponse { Id = id, Config = config };
    }

    public static IpcResponse Failure(long id, string code, string message)
    {
        return new IpcResponse { Id = id, Ok = false, ErrorCode = code, ErrorMessage = message };
    }

    public IpcResponse WithCalibration(CalibrationStatus? status)
    {
        return new IpcResponse
        {
            Id = Id,
            Ok = Ok,
            ErrorCode = ErrorCode,
            ErrorMessage = ErrorMessage,
            State = State,
            Profiles = Profiles,
            Config = Config,
            Calibration = status,
            Message = Message,
        };
    }
}

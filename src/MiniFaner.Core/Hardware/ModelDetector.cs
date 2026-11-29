namespace MiniFaner.Core.Hardware;

public sealed class DetectionResult
{
    public MachineModel? Model { get; init; }
    public MachineIdentity Identity { get; init; } = new();
    public int ChipId { get; init; } = -1;
    public int Score { get; init; }
    public string Reason { get; init; } = string.Empty;
    public bool Supported => Model != null;
    public bool ChipMatches => ChipId >= 0 && (ChipId >> 8) == EcController.ChipHigh && (ChipId & 0xFF) == EcController.ChipLow;
}

public static class ModelDetector
{
    public static DetectionResult Detect(ModelCatalog catalog, MachineIdentity identity, int chipId)
    {
        MachineModel? best = null;
        int bestScore = 0;
        bool chipOk = chipId >= 0 && (chipId >> 8) == EcController.ChipHigh && (chipId & 0xFF) == EcController.ChipLow;

        foreach (MachineModel model in catalog.Models)
        {
            int score = Score(model, identity, chipId);
            if (score > bestScore)
            {
                bestScore = score;
                best = model;
            }
        }

        if (best == null || bestScore < 4)
        {
            string reason = chipId < 0 ? "ec_chip_not_detected" : !chipOk ? "ec_chip_unexpected" : "smbios_no_match";
            return new DetectionResult
            {
                Identity = identity,
                ChipId = chipId,
                Score = bestScore,
                Reason = reason,
            };
        }

        return new DetectionResult
        {
            Identity = identity,
            ChipId = chipId,
            Score = bestScore,
            Model = best,
            Reason = "matched",
        };
    }

    public static int Score(MachineModel model, MachineIdentity identity, int chipId)
    {
        if (chipId >= 0)
        {
            int high = (chipId >> 8) & 0xFF;
            int low = chipId & 0xFF;
            if (high != model.Match.ChipIdHigh || low != model.Match.ChipIdLow)
            {
                return 0;
            }
        }

        int score = 0;
        string pattern = model.Match.SystemProductName ?? string.Empty;
        if (pattern.Length > 0)
        {
            if (Contains(identity.SystemProductName, pattern) || Contains(identity.SystemManufacturer, pattern) || Contains(identity.SystemFamily, pattern))
            {
                score += 4;
            }
        }

        string board = model.Match.BaseBoardProduct ?? string.Empty;
        if (board.Length > 0)
        {
            if (Contains(identity.BaseBoardProduct, board) || Contains(identity.SystemManufacturer, board))
            {
                score += 3;
            }
        }

        string bios = model.Match.BiosVersion ?? string.Empty;
        if (bios.Length > 0 && Contains(identity.BiosVersion, bios))
        {
            score += 1;
        }

        return score;
    }

    static bool Contains(string value, string pattern)
    {
        return value.Length > 0 && value.Contains(pattern, StringComparison.OrdinalIgnoreCase);
    }
}
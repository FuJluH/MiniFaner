using System;

namespace MiniFaner.Core.Hardware;

public static class ModelRepair
{
    const int SafeMinDuty = 18;
    const int SafeMaxDuty = MachineModel.MaxDutyCeiling;
    const int RpmHighAddress = 0x0298;
    const int RpmLowAddress = 0x0299;
    const int LevelRegisterValue = 6;
    const string RepairNote = "исправлено для FIREBAT AM02 и GMKtec M5 Plus: живой регистр скорости 0x1805 с непрерывной перезаписью против сброса EC, тахометр 0x0298:0x0299 big-endian, предел скорости в диапазоне 18..180";

    public static bool Apply(MachineModel model, MachineIdentity? identity)
    {
        if (model == null)
        {
            return false;
        }

        if (!IsCalibrationModel(model))
        {
            return false;
        }

        if (!OnSupportedChip(model) && !IsSupportedMachine(identity))
        {
            return false;
        }

        bool changed = false;

        if (model.DutyReg != ModelRegisters.DutyPrimary)
        {
            model.DutyReg = ModelRegisters.DutyPrimary;
            changed = true;
        }

        if (model.CapReg != ModelRegisters.NoRegister)
        {
            model.CapReg = ModelRegisters.NoRegister;
            changed = true;
        }

        if (model.Rpm == null || model.Rpm.ResolvedKind == RpmKind.None)
        {
            model.Rpm = new RpmSpec { Kind = "regBe", HiAddr = RpmHighAddress, LoAddr = RpmLowAddress, Divisor = 1 };
            changed = true;
        }

        int maxDuty = model.MaxDuty;
        if (maxDuty < SafeMinDuty || maxDuty > SafeMaxDuty)
        {
            model.MaxDuty = Math.Clamp(maxDuty, SafeMinDuty, SafeMaxDuty);
            changed = true;
        }

        if (model.MinDuty < SafeMinDuty || model.MinDuty > model.MaxDuty)
        {
            model.MinDuty = Math.Clamp(model.MinDuty, SafeMinDuty, model.MaxDuty);
            changed = true;
        }

        if (model.LevelReg != ModelRegisters.LevelPrimary)
        {
            model.LevelReg = ModelRegisters.LevelPrimary;
            changed = true;
        }

        if (model.LevelValue != LevelRegisterValue)
        {
            model.LevelValue = LevelRegisterValue;
            changed = true;
        }

        if (changed)
        {
            AppendNote(model);
        }

        return changed;
    }

    static bool OnSupportedChip(MachineModel model)
    {
        return model.Match != null && model.Match.ChipIdHigh == EcController.ChipHigh && model.Match.ChipIdLow == EcController.ChipLow;
    }

    static bool IsSupportedMachine(MachineIdentity? identity)
    {
        return identity != null && (IsM5Plus(identity) || IsAm02(identity));
    }

    static bool IsM5Plus(MachineIdentity identity)
    {
        return ContainsM5Plus(identity.SystemProductName) || ContainsM5Plus(identity.BaseBoardProduct);
    }

    static bool IsAm02(MachineIdentity identity)
    {
        return ContainsAm02(identity.SystemProductName) || ContainsAm02(identity.BaseBoardProduct);
    }

    static bool ContainsM5Plus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return value.Contains("M5 PLUS", StringComparison.OrdinalIgnoreCase)
            || value.Contains("GMKtec", StringComparison.OrdinalIgnoreCase);
    }

    static bool ContainsAm02(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return value.Contains("FIREBAT", StringComparison.OrdinalIgnoreCase)
            || value.Contains("AM02", StringComparison.OrdinalIgnoreCase)
            || value.Contains("ACB19D", StringComparison.OrdinalIgnoreCase);
    }

    static bool IsCalibrationModel(MachineModel model)
    {
        if (string.Equals(model.Source, "calibration", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !string.IsNullOrEmpty(model.Id) && model.Id.StartsWith("cal-", StringComparison.OrdinalIgnoreCase);
    }

    static void AppendNote(MachineModel model)
    {
        if (string.IsNullOrWhiteSpace(model.Notes))
        {
            model.Notes = RepairNote;
            return;
        }

        if (model.Notes.Contains(RepairNote, StringComparison.Ordinal))
        {
            return;
        }

        model.Notes = model.Notes!.TrimEnd() + "; " + RepairNote;
    }
}
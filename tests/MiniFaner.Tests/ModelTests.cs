using MiniFaner.Core.Hardware;

namespace MiniFaner.Tests;

public sealed class ModelTests
{
    [Fact]
    public void DefaultCatalogContainsBothMachines()
    {
        ModelCatalog catalog = ModelCatalog.CreateDefault();
        MachineModel? am02 = catalog.Find("AM02");
        Assert.NotNull(am02);
        Assert.Equal(0x1805, am02!.DutyReg);
        Assert.Equal(0x0298, am02.Rpm.HiAddr);
        Assert.True(am02.HasTachometer);
        Assert.Equal(180, am02.MaxDuty);
        Assert.Equal(ModelRegisters.NoRegister, am02.CapReg);
        Assert.Equal(0, am02.CapValue);
        Assert.Contains(200, am02.KnownUnsafe);

        MachineModel? m5 = catalog.Find("m5plus");
        Assert.NotNull(m5);
        Assert.Equal(0x1805, m5!.DutyReg);
        Assert.Equal(0x0298, m5.Rpm.HiAddr);
        Assert.Equal(0x0299, m5.Rpm.LoAddr);
        Assert.Equal(1, m5.Rpm.Divisor);
        Assert.True(m5.HasTachometer);
        Assert.Equal(18, m5.MinDuty);
        Assert.Equal(180, m5.MaxDuty);
        Assert.Equal(ModelRegisters.NoRegister, m5.CapReg);
        Assert.Equal(0, m5.CapValue);

        Assert.Null(catalog.Find("nope"));
    }

    [Fact]
    public void RpmSpecTreatsStoppedFanSentinelsAsInvalid()
    {
        RpmSpec spec = new() { Kind = "regBe", HiAddr = 0x0298, LoAddr = 0x0299, Divisor = 1 };

        Assert.Equal(-1, spec.Decode(0x1F, 0x40));
        Assert.Equal(-1, spec.Decode(0xFF, 0xFF));
        Assert.Equal(4687, spec.Decode(0x12, 0x4F));
    }

    [Fact]
    public void SaveAndReloadCalibratedModel()
    {
        string dir = Path.Combine(Path.GetTempPath(), "minifaner-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            ModelCatalog catalog = ModelCatalog.CreateDefault();
            MachineModel model = ModelCatalog.CreateM5Plus();
            model.Id = "cal-m5";
            model.MaxDuty = 180;
            model.DutyMap = new List<int[]> { new[] { 20, 900 }, new[] { 180, 4200 } };

            Assert.True(catalog.SaveModel(dir, model, out string path, out string error), error);
            Assert.True(File.Exists(path));

            string json = File.ReadAllText(path);
            Assert.Contains("cal-m5", json);
            Assert.Contains("4200", json);

            ModelCatalog reloaded = ModelCatalog.Load(dir);
            MachineModel? loaded = reloaded.Find("cal-m5");
            Assert.NotNull(loaded);
            Assert.Equal(180, loaded!.MaxDuty);
            Assert.Equal(0x1805, loaded.DutyReg);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public void LoadRepairsRejectedCalibrationFile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "minifaner-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            MachineModel broken = ModelCatalog.CreateM5Plus().Clone();
            broken.Id = "cal-m5-plus";
            broken.DutyReg = 0x1807;
            broken.CapReg = 0x1801;
            broken.CapValue = 200;
            broken.Rpm = new RpmSpec { Kind = "none" };
            broken.MaxDuty = 180;
            File.WriteAllText(Path.Combine(dir, "cal-m5-plus.json"), ModelCatalog.Serialize(broken));

            ModelCatalog catalog = ModelCatalog.Load(dir);
            MachineModel? loaded = catalog.Find("cal-m5-plus");
            Assert.NotNull(loaded);
            Assert.Equal(0x1805, loaded!.DutyReg);
            Assert.Equal(ModelRegisters.NoRegister, loaded.CapReg);
            Assert.Equal(RpmKind.RegBe, loaded.Rpm.ResolvedKind);
            Assert.Equal(0x0298, loaded.Rpm.HiAddr);
            Assert.Equal(0x0299, loaded.Rpm.LoAddr);
            Assert.Equal(1, loaded.Rpm.Divisor);

            MachineModel? saved = ModelCatalog.Load(dir).Find("cal-m5-plus");
            Assert.NotNull(saved);
            Assert.Equal(0x1805, saved!.DutyReg);
            Assert.Equal(ModelRegisters.NoRegister, saved.CapReg);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public void EffectiveMaxDutyRespectsModelAndProfile()
    {
        MachineModel model = ModelCatalog.CreateAm02();
        Assert.Equal(180, model.EffectiveMaxDuty(255));
        Assert.Equal(120, model.EffectiveMaxDuty(120));
        Assert.Equal(18, model.EffectiveMaxDuty(5));
    }

    [Fact]
    public void DetectorMatchesBySmbiosAndChip()
    {
        ModelCatalog catalog = ModelCatalog.CreateDefault();
        MachineIdentity identity = new()
        {
            SystemProductName = "FIREBAT AM02",
            SystemManufacturer = "Firebat Computer",
            BaseBoardProduct = "ACB19D-P12-CH-F",
            BiosVersion = "1.05",
        };

        DetectionResult result = ModelDetector.Detect(catalog, identity, 0x5570);
        Assert.True(result.Supported);
        Assert.Equal("am02", result.Model!.Id);
        Assert.Equal("matched", result.Reason);
        Assert.True(result.ChipMatches);

        DetectionResult wrongChip = ModelDetector.Detect(catalog, identity, 0x8521);
        Assert.False(wrongChip.Supported);
        Assert.Equal("ec_chip_unexpected", wrongChip.Reason);

        DetectionResult unknown = ModelDetector.Detect(catalog, new MachineIdentity(), 0x5570);
        Assert.False(unknown.Supported);
        Assert.Equal("smbios_no_match", unknown.Reason);

        DetectionResult noChip = ModelDetector.Detect(catalog, new MachineIdentity(), -1);
        Assert.False(noChip.Supported);
        Assert.Equal("ec_chip_not_detected", noChip.Reason);
    }

    [Fact]
    public void ValidateRejectsDisallowedRegisters()
    {
        MachineModel temperature = ModelCatalog.CreateAm02().Clone();
        temperature.TempReg = 0x0000;
        Assert.False(ModelCatalog.Validate(temperature, out string temperatureError));
        Assert.Contains("0x0470", temperatureError);

        MachineModel duty = ModelCatalog.CreateAm02().Clone();
        duty.DutyReg = 0x1807;
        Assert.False(ModelCatalog.Validate(duty, out string dutyError));
        Assert.Contains("0x1805", dutyError);

        MachineModel cap = ModelCatalog.CreateAm02().Clone();
        cap.CapReg = 0x1801;
        Assert.False(ModelCatalog.Validate(cap, out string capError));
        Assert.Contains("регистр ограничения", capError);

        Assert.True(ModelCatalog.Validate(ModelCatalog.CreateAm02(), out string am02Error), am02Error);
        Assert.True(ModelCatalog.Validate(ModelCatalog.CreateM5Plus(), out string m5Error), m5Error);
    }

    [Fact]
    public void ValidateRejectsUnsafeValuesNotAboveMaxDuty()
    {
        MachineModel model = ModelCatalog.CreateAm02().Clone();
        Assert.True(ModelCatalog.Validate(model, out string error), error);

        model.KnownUnsafe.Add(180);
        Assert.False(ModelCatalog.Validate(model, out string equalError));
        Assert.Contains("180", equalError);

        MachineModel lower = ModelCatalog.CreateAm02().Clone();
        lower.KnownUnsafe = new List<int> { 120 };
        Assert.False(ModelCatalog.Validate(lower, out _));

        MachineModel raised = ModelCatalog.CreateAm02().Clone();
        raised.MaxDuty = 180;
        raised.KnownUnsafe = new List<int> { 180 };
        Assert.False(ModelCatalog.Validate(raised, out _));

        raised.KnownUnsafe = new List<int> { 200 };
        Assert.True(ModelCatalog.Validate(raised, out string raisedError), raisedError);
    }

    [Fact]
    public void ValidateTreatsCapValueAsInformationalOnly()
    {
        MachineModel model = ModelCatalog.CreateAm02().Clone();
        model.CapValue = 100;
        Assert.True(ModelCatalog.Validate(model, out string error), error);

        MachineModel noCap = ModelCatalog.CreateAm02().Clone();
        noCap.CapReg = ModelRegisters.NoRegister;
        noCap.CapValue = 0;
        Assert.True(ModelCatalog.Validate(noCap, out string noCapError), noCapError);

        MachineModel badCap = ModelCatalog.CreateAm02().Clone();
        badCap.CapReg = 0x1801;
        Assert.False(ModelCatalog.Validate(badCap, out string badCapError));
        Assert.Contains("регистр ограничения", badCapError);
    }

    [Fact]
    public void ValidateAcceptsCounterTachometer()
    {
        MachineModel model = ModelCatalog.CreateM5Plus().Clone();
        model.TempReg = ModelRegisters.TemperatureFallback;
        model.Rpm = new RpmSpec { Kind = "counter", HiAddr = 0x0298, LoAddr = 0x0299, Divisor = 900000 };
        Assert.True(ModelCatalog.Validate(model, out string error), error);
        Assert.True(model.HasTachometer);

        MachineModel badAddresses = model.Clone();
        badAddresses.Rpm = new RpmSpec { Kind = "counter", HiAddr = 0x0298, LoAddr = 0x0290, Divisor = 900000 };
        Assert.False(ModelCatalog.Validate(badAddresses, out _));

        MachineModel badDivisor = model.Clone();
        badDivisor.Rpm = new RpmSpec { Kind = "counter", HiAddr = 0x0298, LoAddr = 0x0299, Divisor = 0 };
        Assert.False(ModelCatalog.Validate(badDivisor, out _));
    }

    [Fact]
    public void RepairFixesM5CalibrationModelOnce()
    {
        MachineIdentity identity = new()
        {
            SystemProductName = "M5 PLUS",
            BaseBoardProduct = "GMKtec",
            BiosVersion = "M5 PLUS 1.03",
        };
        MachineModel model = ModelCatalog.CreateM5Plus().Clone();
        model.Id = "cal-m5-plus";
        model.Source = "calibration";
        model.DutyReg = 0x1807;
        model.CapReg = 0x1801;
        model.CapValue = 200;
        model.Rpm = new RpmSpec { Kind = "none" };
        model.MinDuty = 20;
        model.MaxDuty = 180;

        Assert.True(ModelRepair.Apply(model, identity));
        Assert.Equal(0x1805, model.DutyReg);
        Assert.Equal(ModelRegisters.NoRegister, model.CapReg);
        Assert.Equal("regBe", model.Rpm.Kind);
        Assert.Equal(RpmKind.RegBe, model.Rpm.ResolvedKind);
        Assert.Equal(0x0298, model.Rpm.HiAddr);
        Assert.Equal(0x0299, model.Rpm.LoAddr);
        Assert.Equal(1, model.Rpm.Divisor);
        Assert.True(model.HasTachometer);
        Assert.Equal(180, model.MaxDuty);
        Assert.Equal(20, model.MinDuty);
        Assert.Contains("0x1805", model.Notes!);
        Assert.True(ModelCatalog.Validate(model, out string error), error);

        Assert.False(ModelRepair.Apply(model, identity));
        Assert.Equal(0x1805, model.DutyReg);
    }

    [Fact]
    public void RepairFixesAm02CalibrationModel()
    {
        MachineIdentity identity = new()
        {
            SystemProductName = "FIREBAT AM02",
            BaseBoardProduct = "ACB19D-P12-CH-F",
        };
        MachineModel model = ModelCatalog.CreateAm02().Clone();
        model.Id = "cal-firebat-am02";
        model.Source = "calibration";
        model.DutyReg = 0x1807;
        model.CapReg = 0x1801;
        model.CapValue = 200;
        model.Rpm = new RpmSpec { Kind = "none" };
        model.MinDuty = 10;
        model.MaxDuty = 180;

        Assert.True(ModelRepair.Apply(model, identity));
        Assert.Equal(0x1805, model.DutyReg);
        Assert.Equal(ModelRegisters.NoRegister, model.CapReg);
        Assert.Equal(RpmKind.RegBe, model.Rpm.ResolvedKind);
        Assert.Equal(0x0298, model.Rpm.HiAddr);
        Assert.Equal(0x0299, model.Rpm.LoAddr);
        Assert.Equal(1, model.Rpm.Divisor);
        Assert.Equal(18, model.MinDuty);
        Assert.Equal(180, model.MaxDuty);
        Assert.Contains("исправлено", model.Notes!);
        Assert.True(ModelCatalog.Validate(model, out string error), error);

        Assert.False(ModelRepair.Apply(model, identity));
    }

    [Fact]
    public void RepairSkipsBuiltinAndUnknownMachinesAndClampsHighLimit()
    {
        MachineIdentity m5 = new() { SystemProductName = "M5 PLUS" };

        MachineModel builtin = ModelCatalog.CreateM5Plus().Clone();
        builtin.DutyReg = 0x1807;
        Assert.False(ModelRepair.Apply(builtin, m5));
        Assert.Equal(0x1807, builtin.DutyReg);

        MachineIdentity unknown = new() { SystemProductName = "LENOVO", BaseBoardProduct = "UNKNOWN" };
        MachineModel unknownModel = ModelCatalog.CreateM5Plus().Clone();
        unknownModel.Id = "cal-unknown";
        unknownModel.Source = "calibration";
        unknownModel.DutyReg = 0x1807;
        unknownModel.Match.ChipIdHigh = 0x85;
        unknownModel.Match.ChipIdLow = 0x21;
        Assert.False(ModelRepair.Apply(unknownModel, unknown));
        Assert.Equal(0x1807, unknownModel.DutyReg);

        MachineModel high = ModelCatalog.CreateM5Plus().Clone();
        high.Id = "cal-m5-high";
        high.Source = "calibration";
        high.DutyReg = 0x1807;
        high.MaxDuty = 180;
        high.MinDuty = 20;
        Assert.True(ModelRepair.Apply(high, m5));
        Assert.Equal(180, high.MaxDuty);
        Assert.True(ModelCatalog.Validate(high, out string highError), highError);
    }

    [Fact]
    public void BuiltinModelsCarryLevelRegister()
    {
        MachineModel m5 = ModelCatalog.CreateM5Plus();
        Assert.Equal(0x077D, ModelRegisters.LevelPrimary);
        Assert.Equal(ModelRegisters.LevelPrimary, m5.LevelReg);
        Assert.Equal(6, m5.LevelValue);
        Assert.True(ModelCatalog.Validate(m5, out string m5Error), m5Error);

        MachineModel am02 = ModelCatalog.CreateAm02();
        Assert.Equal(ModelRegisters.LevelPrimary, am02.LevelReg);
        Assert.Equal(6, am02.LevelValue);
        Assert.True(ModelCatalog.Validate(am02, out string am02Error), am02Error);

        ModelCatalog catalog = ModelCatalog.CreateDefault();
        Assert.Equal(0x077D, catalog.Find("m5plus")!.LevelReg);
        Assert.Equal(0x077D, catalog.Find("am02")!.LevelReg);
        Assert.Equal(6, catalog.Find("am02")!.LevelValue);
    }

    [Fact]
    public void CloneCopiesLevelFields()
    {
        MachineModel model = ModelCatalog.CreateM5Plus().Clone();
        MachineModel copy = model.Clone();
        Assert.Equal(0x077D, copy.LevelReg);
        Assert.Equal(6, copy.LevelValue);
        copy.LevelReg = ModelRegisters.NoRegister;
        copy.LevelValue = 0;
        Assert.Equal(0x077D, model.LevelReg);
        Assert.Equal(6, model.LevelValue);
    }

    [Fact]
    public void ValidateRejectsMalformedLevelRegister()
    {
        MachineModel absent = ModelCatalog.CreateM5Plus().Clone();
        absent.LevelReg = ModelRegisters.NoRegister;
        absent.LevelValue = 0;
        Assert.True(ModelCatalog.Validate(absent, out string absentError), absentError);

        MachineModel levelWithoutValue = ModelCatalog.CreateM5Plus().Clone();
        levelWithoutValue.LevelValue = 0;
        Assert.False(ModelCatalog.Validate(levelWithoutValue, out string missingError));
        Assert.Contains("регистр уровня", missingError);

        MachineModel valueWithoutLevel = ModelCatalog.CreateAm02().Clone();
        valueWithoutLevel.LevelReg = ModelRegisters.NoRegister;
        valueWithoutLevel.LevelValue = 6;
        Assert.False(ModelCatalog.Validate(valueWithoutLevel, out _));

        MachineModel foreignRegister = ModelCatalog.CreateM5Plus().Clone();
        foreignRegister.LevelReg = 0x1807;
        Assert.False(ModelCatalog.Validate(foreignRegister, out _));

        MachineModel tooHigh = ModelCatalog.CreateM5Plus().Clone();
        tooHigh.LevelValue = 256;
        Assert.False(ModelCatalog.Validate(tooHigh, out _));

        MachineModel clash = ModelCatalog.CreateM5Plus().Clone();
        clash.TempReg = ModelRegisters.TemperatureFallback;
        clash.LevelReg = ModelRegisters.TemperatureFallback;
        Assert.False(ModelCatalog.Validate(clash, out string clashError));
        Assert.Contains("регистр уровня", clashError);
    }

    [Fact]
    public void RepairAddsLevelRegisterToM5CalibrationModel()
    {
        MachineIdentity identity = new()
        {
            SystemProductName = "M5 PLUS",
            BaseBoardProduct = "GMKtec",
        };
        MachineModel model = ModelCatalog.CreateM5Plus().Clone();
        model.Id = "cal-m5-level";
        model.Source = "calibration";
        model.DutyReg = 0x1807;
        model.LevelReg = ModelRegisters.NoRegister;
        model.LevelValue = 0;

        Assert.True(ModelRepair.Apply(model, identity));
        Assert.Equal(0x077D, model.LevelReg);
        Assert.Equal(6, model.LevelValue);
        Assert.True(ModelCatalog.Validate(model, out string error), error);
        Assert.False(ModelRepair.Apply(model, identity));
        Assert.Equal(6, model.LevelValue);

        MachineModel wrongValue = ModelCatalog.CreateM5Plus().Clone();
        wrongValue.Id = "cal-m5-wrong-level";
        wrongValue.Source = "calibration";
        wrongValue.LevelValue = 9;
        Assert.True(ModelRepair.Apply(wrongValue, identity));
        Assert.Equal(6, wrongValue.LevelValue);
        Assert.False(ModelRepair.Apply(wrongValue, identity));

        MachineIdentity am02Identity = new()
        {
            SystemProductName = "FIREBAT AM02",
            BaseBoardProduct = "ACB19D-P12-CH-F",
        };
        MachineModel am02 = ModelCatalog.CreateAm02().Clone();
        am02.Id = "cal-am02-level";
        am02.Source = "calibration";
        am02.DutyReg = 0x1807;
        Assert.True(ModelRepair.Apply(am02, am02Identity));
        Assert.Equal(ModelRegisters.LevelPrimary, am02.LevelReg);
        Assert.Equal(6, am02.LevelValue);

        MachineModel m5ByMatch = ModelCatalog.CreateM5Plus().Clone();
        m5ByMatch.Id = "cal-match-level";
        m5ByMatch.Source = "calibration";
        m5ByMatch.LevelReg = ModelRegisters.NoRegister;
        m5ByMatch.LevelValue = 0;
        Assert.True(ModelRepair.Apply(m5ByMatch, null));
        Assert.Equal(0x077D, m5ByMatch.LevelReg);
        Assert.Equal(6, m5ByMatch.LevelValue);
    }
}

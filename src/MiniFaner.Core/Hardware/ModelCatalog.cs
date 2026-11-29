using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;

using MiniFaner.Core.Localization;

namespace MiniFaner.Core.Hardware;

public sealed class ModelCatalog
{
    static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    static readonly Regex IdPattern = new("^[a-z0-9][a-z0-9._-]{0,63}$", RegexOptions.CultureInvariant);

    readonly List<MachineModel> _models = new();
    readonly List<string> _warnings = new();

    public IReadOnlyList<MachineModel> Models => _models;
    public IReadOnlyList<string> Warnings => _warnings;

    public static JsonSerializerOptions JsonOptions => Options;

    public static MachineModel CreateAm02()
    {
        return new MachineModel
        {
            Id = "am02",
            Name = "FIREBAT AM02",
            Match = new ModelMatch
            {
                SystemProductName = "Firebat Computer",
                BaseBoardProduct = "ACB19D-P12-CH-F",
                BiosVersion = "1.05",
            },
            TempReg = ModelRegisters.TemperaturePrimary,
            DutyReg = ModelRegisters.DutyPrimary,
            CapReg = ModelRegisters.NoRegister,
            CapValue = 0,
            Rpm = new RpmSpec { Kind = "regBe", HiAddr = 0x0298, LoAddr = 0x0299, Divisor = 1 },
            MinDuty = 18,
            MaxDuty = MachineModel.MaxDutyCeiling,
            LevelReg = ModelRegisters.LevelPrimary,
            LevelValue = 6,
            KnownUnsafe = new List<int> { 200, 220, 255 },
            DutyMap = new List<int[]>
            {
                new[] { 20, 887 },
                new[] { 40, 1670 },
                new[] { 60, 2276 },
                new[] { 80, 2778 },
                new[] { 100, 3223 },
                new[] { 120, 3623 },
                new[] { 140, 4007 },
                new[] { 160, 4329 },
                new[] { 180, 4617 },
            },
            Notes = "live duty 0x1805, rpm 0x0298:0x0299 big-endian, duty above 180 falls out of the working range",
            Source = "builtin",
        };
    }

    public static MachineModel CreateM5Plus()
    {
        return new MachineModel
        {
            Id = "m5plus",
            Name = "GMKtec M5 Plus",
            Match = new ModelMatch
            {
                SystemProductName = "M5 PLUS",
                BaseBoardProduct = "GMKtec",
                BiosVersion = "M5 PLUS 1.03",
            },
            TempReg = ModelRegisters.TemperaturePrimary,
            DutyReg = ModelRegisters.DutyPrimary,
            CapReg = ModelRegisters.NoRegister,
            CapValue = 0,
            LevelReg = ModelRegisters.LevelPrimary,
            LevelValue = 6,
            Rpm = new RpmSpec { Kind = "regBe", HiAddr = 0x0298, LoAddr = 0x0299, Divisor = 1 },
            MinDuty = 18,
            MaxDuty = MachineModel.MaxDutyCeiling,
            KnownUnsafe = new List<int> { 200, 220, 255 },
            DutyMap = new List<int[]>
            {
                new[] { 20, 499 },
                new[] { 40, 1177 },
                new[] { 60, 1806 },
                new[] { 75, 2268 },
                new[] { 91, 2703 },
                new[] { 110, 3107 },
                new[] { 130, 3594 },
                new[] { 160, 4161 },
            },
            Notes = "live duty 0x1805, EC firmware overwrites it about once per second so the duty must be rewritten continuously, rpm 0x0298:0x0299 big-endian, stock curve tops at 180",
            Source = "builtin",
        };
    }

    public static ModelCatalog CreateDefault()
    {
        ModelCatalog catalog = new();
        catalog.Add(CreateAm02());
        catalog.Add(CreateM5Plus());
        return catalog;
    }

    public static bool Validate(MachineModel? model, out string error)
    {
        error = string.Empty;
        if (model == null)
        {
            error = L.T("модель отсутствует", "model is missing");
            return false;
        }

        if (string.IsNullOrEmpty(model.Id) || !IdPattern.IsMatch(model.Id))
        {
            error = L.T("некорректный идентификатор модели", "invalid model identifier");
            return false;
        }

        if (string.IsNullOrWhiteSpace(model.Name))
        {
            error = L.T("пустое название модели", "model name is empty");
            return false;
        }

        if (model.Match == null)
        {
            error = L.T("не заданы признаки определения модели", "model detection attributes are not set");
            return false;
        }

        if (!ModelRegisters.IsTemperatureAllowed(model.TempReg))
        {
            error = L.T("регистр температуры должен быть 0x0470 или 0x0070", "temperature register must be 0x0470 or 0x0070");
            return false;
        }

        if (!ModelRegisters.IsDutyAllowed(model.DutyReg))
        {
            error = L.T("регистр скорости должен быть 0x1805", "speed register must be 0x1805");
            return false;
        }

        if (!ModelRegisters.IsCapAllowed(model.CapReg))
        {
            error = L.T("регистр ограничения должен быть 0", "cap register must be 0");
            return false;
        }

        if (!ModelRegisters.IsLevelAllowed(model.LevelReg, model.LevelValue))
        {
            error = L.T("регистр уровня должен быть 0x077D со значением 1..255 или отсутствовать", "level register must be 0x077D with a value in 1..255 or be absent");
            return false;
        }

        if (model.LevelReg != ModelRegisters.NoRegister && (model.LevelReg == model.TempReg || model.LevelReg == model.DutyReg || model.LevelReg == model.CapReg))
        {
            error = L.T("регистр уровня совпадает с регистром температуры или управления", "level register matches a temperature or control register");
            return false;
        }

        if (model.MinDuty < 18 || model.MinDuty > MachineModel.MaxDutyCeiling)
        {
            error = L.T("минимальная скорость вне диапазона 18..180", "minimum speed is outside the 18..180 range");
            return false;
        }

        if (model.MaxDuty < 18 || model.MaxDuty > MachineModel.MaxDutyCeiling)
        {
            error = L.T("максимальная скорость вне диапазона 18..180", "maximum speed is outside the 18..180 range");
            return false;
        }

        if (model.MaxDuty < model.MinDuty)
        {
            error = L.T("максимальная скорость меньше минимальной", "maximum speed is less than the minimum");
            return false;
        }

        if (model.KnownUnsafe != null)
        {
            foreach (int unsafeValue in model.KnownUnsafe)
            {
                if (unsafeValue <= model.MaxDuty)
                {
                    error = L.F("небезопасное значение {0} не превышает максимальную скорость {1}", "unsafe value {0} does not exceed the maximum speed {1}", unsafeValue, model.MaxDuty);
                    return false;
                }
            }
        }

        if (model.TempReg == model.DutyReg || model.TempReg == model.CapReg)
        {
            error = L.T("регистр температуры совпадает с регистром управления", "temperature register matches a control register");
            return false;
        }

        if (model.Rpm == null)
        {
            error = L.T("не заданы параметры тахометра", "tachometer parameters are not set");
            return false;
        }

        RpmKind kind = model.Rpm.ResolvedKind;
        if (kind != RpmKind.None && kind != RpmKind.RegBe && kind != RpmKind.Counter)
        {
            error = L.T("неподдерживаемый источник оборотов", "unsupported RPM source");
            return false;
        }

        if (kind != RpmKind.None)
        {
            if (model.Rpm.HiAddr < 0x0000 || model.Rpm.HiAddr > 0x1FFF || model.Rpm.LoAddr < 0x0000 || model.Rpm.LoAddr > 0x1FFF)
            {
                error = L.T("адреса оборотов вне диапазона 0x0000..0x1FFF", "RPM addresses are outside the 0x0000..0x1FFF range");
                return false;
            }

            if (Math.Abs(model.Rpm.HiAddr - model.Rpm.LoAddr) != 1)
            {
                error = L.T("старший адрес оборотов должен быть на единицу больше младшего", "high RPM address must be one greater than the low one");
                return false;
            }

            if (model.Rpm.Divisor < 1)
            {
                error = L.T("делитель оборотов должен быть не меньше 1", "RPM divisor must be at least 1");
                return false;
            }
        }

        return true;
    }

    public static ModelCatalog Load(string modelsDirectory)
    {
        ModelCatalog catalog = CreateDefault();
        catalog.LoadDirectory(modelsDirectory);
        return catalog;
    }

    public void Add(MachineModel model)
    {
        MachineModel? existing = _models.Find(m => string.Equals(m.Id, model.Id, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            _models.Remove(existing);
        }

        _models.Add(model);
    }

    public MachineModel? Find(string id)
    {
        return _models.Find(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    public void LoadDirectory(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return;
        }

        string[] files;
        try
        {
            files = Directory.GetFiles(directory, "*.json");
        }
        catch (Exception ex)
        {
            _warnings.Add("models_directory_failed " + directory + ": " + ex.Message);
            return;
        }

        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        foreach (string file in files)
        {
            if (!HasTrustedOwner(file, out string owner))
            {
                _warnings.Add(L.F("Модель отклонена {0}: владелец {1} не SYSTEM и не BUILTIN\\Administrators", "Model rejected {0}: owner {1} is neither SYSTEM nor BUILTIN\\Administrators", file, owner));
                continue;
            }

            try
            {
                MachineModel? model = JsonSerializer.Deserialize<MachineModel>(File.ReadAllText(file), Options);
                if (model == null)
                {
                    _warnings.Add(L.F("Модель отклонена {0}: пустой файл", "Model rejected {0}: empty file", file));
                    continue;
                }

                if (!Validate(model, out string validationError))
                {
                    if (!ModelRepair.Apply(model, null))
                    {
                        _warnings.Add(L.F("Модель отклонена {0}: {1}", "Model rejected {0}: {1}", file, validationError));
                        continue;
                    }

                    if (!Validate(model, out validationError))
                    {
                        _warnings.Add(L.F("Модель отклонена {0}: {1}", "Model rejected {0}: {1}", file, validationError));
                        continue;
                    }

                    if (SaveModel(directory, model, out string repairedPath, out string repairError))
                    {
                        _warnings.Add(L.F("Модель исправлена по карте IT5570E: {0}", "Model repaired to the IT5570E map: {0}", repairedPath));
                    }
                    else
                    {
                        _warnings.Add(L.F("Модель исправлена в памяти, файл не сохранён: {0}", "Model repaired in memory, file not saved: {0}", repairError));
                    }
                }

                model.Source = file;
                Add(model);
            }
            catch (Exception ex)
            {
                _warnings.Add("model_parse_failed " + file + ": " + ex.Message);
            }
        }
    }

    static bool HasTrustedOwner(string path, out string owner)
    {
        owner = "не определён";
        try
        {
            FileSecurity security = new FileInfo(path).GetAccessControl(AccessControlSections.Owner);
            IdentityReference? reference = security.GetOwner(typeof(SecurityIdentifier));
            if (reference is not SecurityIdentifier sid)
            {
                return false;
            }

            owner = sid.Value;
            try
            {
                owner = sid.Translate(typeof(NTAccount)).Value;
            }
            catch (IdentityNotMappedException)
            {
            }

            return sid.IsWellKnown(WellKnownSidType.LocalSystemSid) || sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid);
        }
        catch (Exception ex)
        {
            owner = ex.Message;
            return false;
        }
    }

    public static string Serialize(MachineModel model)
    {
        return JsonSerializer.Serialize(model, Options);
    }

    public bool SaveModel(string directory, MachineModel model, out string path, out string error)
    {
        path = Path.Combine(directory, model.Id + ".json");
        error = string.Empty;
        try
        {
            Directory.CreateDirectory(directory);
            string temp = path + ".tmp";
            File.WriteAllText(temp, Serialize(model));
            File.Move(temp, path, true);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
using Map = System.Collections.Generic.Dictionary<string, string>;

enum Cladding
{
    Both = 1,
    None,
    Top,
    Bottom
}

sealed record MaterialEntry(string Id, string Kind, decimal Mm, string Name, string Standard)
{
    public int? CopperSides
    {
        get; init;
    }
    public string Caption => (Name + " " + Standard).Trim();
    public string Size => Mm.ToString("0.######", CultureInfo.GetCultureInfo("ru-RU")) + " мм";
    public override string ToString() => $"{Templates.MaterialType(Kind)} · {Size} · {Caption}";

    public XElement Xml() => new XElement("Material",
        new XAttribute("id", Id), new XAttribute("kind", Kind), new XAttribute("mm", Mm),
        new XAttribute("name", Name), new XAttribute("standard", Standard),
        Kind == "Ядро" ? new XAttribute("clad", CopperSides switch
        {
            0 => "false",
            1 => "single",
            2 => "true",
            _ => "unknown"
        }) : null);

    public static MaterialEntry FromXml(XElement item)
    {
        string id = item.A("id").Trim();
        string kind = item.A("kind").Trim();
        int? sides = null;
        if (kind == "Ядро")
        {
            if (item.A("clad") == "single")
                sides = 1;
            else if (bool.TryParse(item.A("clad"), out var value))
                sides = value ? 2 : 0;
            else if (item.Attribute("clad") == null && (id.StartsWith("l135-") || id.StartsWith("sf235-")))
                sides = 2;
        }
        return new MaterialEntry(id, kind, MaterialCatalog.Millimeters(item.A("mm")),
            item.A("name").Trim(), item.A("standard").Trim())
        {
            CopperSides = sides
        };
    }
}

sealed record BoardLayer(string Key, string Kind, string Material, string Thickness)
{
    public Cladding? Clad
    {
        get; init;
    }
    public decimal Mm => MaterialCatalog.Millimeters(Thickness);
    public bool Compatible(MaterialEntry item) =>
        item.Kind == Kind && (Clad == null || item.CopperSides == null || item.CopperSides == CopperSides);

    int CopperSides => Clad switch
    {
        Cladding.None => 0,
        Cladding.Both => 2,
        _ => 1
    };

    public Cladding? SavedCladding(XElement options)
    {
        var core = options?.Elements("Core").FirstOrDefault(e => e.A("key") == Key && e.A("source") == Signature);
        var value = core.A("clad");
        if (bool.TryParse(value, out var answer))
            return answer ? Cladding.Both : Cladding.None;
        return value switch
        {
            "top" => Cladding.Top,
            "bottom" => Cladding.Bottom,
            _ => null
        };
    }

    public void SetCladding(XElement options, Cladding clad)
    {
        string value = clad switch
        {
            Cladding.Both => "true",
            Cladding.None => "false",
            Cladding.Top => "top",
            Cladding.Bottom => "bottom",
            _ => throw new ArgumentOutOfRangeException(nameof(clad))
        };
        options.Add(new XElement("Core", new XAttribute("key", Key),
            new XAttribute("source", Signature), new XAttribute("clad", value)));
    }

    public string Signature => Mm > 0
        ? FormattableString.Invariant($"{Kind}|{Material}|{Mm:0.###}")
        : $"{Kind}|{Material}|{Thickness}";

    public string Selection(XElement options) =>
        options?.Elements("Layer").FirstOrDefault(x => x.A("key") == Key && x.A("source") == Signature).A("choice") ?? "";

    public void Remember(XElement options, string choice)
    {
        if (choice != "")
            options.Add(new XElement("Layer", new XAttribute("key", Key),
                new XAttribute("source", Signature), new XAttribute("choice", choice)));
    }

    public List<MaterialEntry> Candidates(List<MaterialEntry> catalog)
    {
        decimal thickness = Mm;
        if (thickness == 0)
            return [];
        return catalog.Where(m => Compatible(m) && m.Mm == thickness).ToList();
    }
}

static class MaterialCatalog
{
    // Размеры хранятся в мм. Сравнение до 1 мкм устраняет округление при переводе из mil.
    public static decimal Millimeters(string text)
    {
        var match = Regex.Match(text.Trim().ToLowerInvariant(), @"^(\d+(?:[.,]\d+)?|[.,]\d+)\s*(mm|мм|mil|mils|мкм|um|µm|μm)?$");
        if (!match.Success || !decimal.TryParse(match.Groups[1].Value.Replace(',', '.'),
                NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) || value > 1000000)
            return 0;
        decimal size = match.Groups[2].Value switch
        {
            "mil" or "mils" => value * 0.0254m,
            "мкм" or "um" or "µm" or "μm" => value / 1000m,
            _ => value
        };
        return Math.Round(size, 3, MidpointRounding.AwayFromZero);
    }

    public static List<MaterialEntry> Read(XElement prefs)
    {
        var entries = new List<MaterialEntry>();
        foreach (var item in prefs.Element("MaterialCatalog")?.Elements("Material") ?? [])
        {
            var entry = MaterialEntry.FromXml(item);
            if (entry.Mm > 0 && entry.Id != "" && entry.Name != "")
                entries.Add(entry);
        }
        return entries;
    }

    public static string DefaultPath => Path.Combine(DataDir, "Materials.xml");

    public static XElement Export(IEnumerable<MaterialEntry> entries) =>
        new XElement("MaterialCatalog", new XAttribute("version", 1), entries.Select(e => e.Xml()));

    public static List<MaterialEntry> ImportFile(string path)
    {
        var config = new System.Xml.XmlReaderSettings
        {
            DtdProcessing = System.Xml.DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 4000000
        };
        using var stream = File.OpenRead(path);
        using var reader = System.Xml.XmlReader.Create(stream, config);
        var root = XElement.Load(reader);
        if (root.Name != "MaterialCatalog" || root.A("version") != "1")
            throw new InvalidDataException("Выберите XML-справочник материалов DocGOST2 версии 1.");

        var entries = new List<MaterialEntry>();
        var ids = new HashSet<string>();
        var keys = new HashSet<(string, decimal, string)>();
        foreach (var row in root.Elements())
        {
            var entry = MaterialEntry.FromXml(row);
            if (row.Attribute("clad") != null && row.A("clad") is not ("unknown" or "single") && !bool.TryParse(row.A("clad"), out _))
                throw new InvalidDataException("Проверьте признак фольгирования.");
            if (row.Name != "Material" || !Templates.Materials.ContainsKey(entry.Kind) ||
                entry.Mm <= 0 || entry.Name == "" || entry.Id is "" or "template" ||
                !ids.Add(entry.Id) || !keys.Add(Key(entry)))
                throw new InvalidDataException($"Некорректная или повторная запись № {entries.Count + 1}. Проверьте тип, толщину, имя и идентификатор.");
            entries.Add(entry);
        }
        return entries;
    }

    static (string, decimal, string) Key(MaterialEntry item) =>
        (item.Kind, item.Mm, item.Caption.ToUpperInvariant());

    public static int Merge(List<MaterialEntry> current, IEnumerable<MaterialEntry> incoming)
    {
        int initial = current.Count;
        var ids = current.Select(e => e.Id).ToHashSet();
        var keys = current.Select(Key).ToHashSet();
        foreach (var item in incoming)
        {
            if (ids.Contains(item.Id) || !keys.Add(Key(item)))
                continue;
            ids.Add(item.Id);
            current.Add(item);
        }
        return current.Count - initial;
    }

    public static void Initialize(XElement preferences)
    {
        var catalog = preferences.Child("MaterialCatalog");
        if (catalog.A("version") == "1")
            return;
        var entries = Read(preferences);
        Merge(entries, ImportFile(DefaultPath));
        catalog.ReplaceWith(Export(entries));
    }

    public static IEnumerable<BoardLayer> Layers(Map data)
    {
        foreach (var key in data.Keys.Where(k => Regex.IsMatch(k, @"^layer\d+$")))
            yield return new BoardLayer(key, data.GetValueOrDefault("_kind" + key, "Прочее"),
                data[key], data.GetValueOrDefault("_size" + key, ""));
    }

    public static readonly BoardLayer UnspecifiedCore = new("layer0", "Ядро", "", "");

    public static bool MissingStack(Map data)
    {
        return data.ContainsKey("_hasBoard") && !Layers(data).Any(l => l.Kind is "Ядро" or "Препрег" or "Фольга");
    }

    // В Altium диэлектрик под проводником имеет тот же номер слоя.
    // Сортируем только для расчёта соседства, сохраняя исходные ключи импорта.
    public static IEnumerable<BoardLayer> BillLayers(Map data, XElement options)
    {
        var layers = Layers(data).ToList();
        if (MissingStack(data) && UnspecifiedCore.SavedCladding(options).HasValue)
            layers.Add(UnspecifiedCore);
        var stack = layers.Where(l => l.Kind is "Фольга" or "Ядро" or "Препрег")
            .OrderBy(l => data.GetValueOrDefault("_stack" + l.Key, "").PadLeft(16, '0'), StringComparer.Ordinal)
            .ToList();
        var included = new HashSet<string>();
        var missing = new Dictionary<int, BoardLayer>();
        for (int i = 0; i < stack.Count; i++)
        {
            var core = stack[i];
            if (core.Kind != "Ядро" || core.SavedCladding(options) is not Cladding clad)
                continue;

            foreach (int side in new[] { -1, 1 })
            {
                var face = side < 0 ? Cladding.Top : Cladding.Bottom;
                bool covered = clad == Cladding.Both || clad == face;
                int neighbor = i + side;
                if (neighbor >= 0 && neighbor < stack.Count && stack[neighbor].Kind == "Фольга")
                {
                    if (covered)
                        included.Add(stack[neighbor].Key);
                    continue;
                }

                // Если толщина не задана, материал можно выбрать вручную.
                if (data.GetValueOrDefault("_copperCount") == "1")
                {
                    if (clad != Cladding.None || side > 0 || stack.Any(l => l.Kind == "Фольга"))
                        continue;
                }
                int boundary = side < 0 ? i : i + 1;
                missing[boundary] = new BoardLayer("foil-" + boundary, "Фольга", "", "");
                if (covered)
                    included.Add(missing[boundary].Key);
            }
        }
        foreach (var layer in layers.Concat(missing.Values))
        {
            if (!included.Contains(layer.Key))
                yield return layer with
                {
                    Clad = layer.SavedCladding(options)
                };
        }
    }

    public static IEnumerable<(string Key, string Name, string Id)> Resolve(Map data, XElement prefs, XElement options)
    {
        var catalog = Read(prefs);
        foreach (var layer in BillLayers(data, options))
        {
            var choice = layer.Selection(options);
            MaterialEntry entry = null;
            if (choice == "")
            {
                var matches = layer.Candidates(catalog);
                if (matches.Count == 1)
                    entry = matches[0];
            }
            else if (choice != "template")
                entry = catalog.FirstOrDefault(e => layer.Compatible(e) && e.Id == choice);

            var caption = entry?.Caption ?? Templates.Material(prefs, layer.Kind, layer.Material, layer.Thickness, layer.Clad);
            if (caption != "")
                yield return (layer.Key, caption, entry?.Id ?? "");
        }

        foreach (var extra in options?.Elements("AdditionalMaterial") ?? [])
        {
            var entry = catalog.FirstOrDefault(e => e.Id == extra.A("id"));
            if (entry != null)
                yield return ("manual:" + entry.Id, entry.Caption, entry.Id);
        }
    }
}

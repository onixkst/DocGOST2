using Map = System.Collections.Generic.Dictionary<string, string>;

sealed record MaterialEntry(string Id, string Kind, decimal Mm, string Name, string Standard)
{
    public string Caption => (Name + " " + Standard).Trim();
    public string Size => Mm.ToString("0.######", CultureInfo.GetCultureInfo("ru-RU")) + " мм";
    public override string ToString() => $"{Kind} · {Size} · {Caption}";

    public XElement Xml() => new XElement("Material",
        new XAttribute("id", Id), new XAttribute("kind", Kind), new XAttribute("mm", Mm),
        new XAttribute("name", Name), new XAttribute("standard", Standard));
}

sealed record BoardLayer(string Key, string Kind, string Material, string Thickness)
{
    public decimal Mm => MaterialCatalog.Millimeters(Thickness);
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
        return catalog.Where(m => m.Kind == Kind && m.Mm == thickness).ToList();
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
            var entry = new MaterialEntry(item.A("id"), item.A("kind"), Millimeters(item.A("mm")),
                item.A("name"), item.A("standard"));
            if (entry.Mm > 0 && entry.Id != "" && entry.Name != "")
                entries.Add(entry);
        }
        return entries;
    }

    public static IEnumerable<BoardLayer> Layers(Map data)
    {
        foreach (var key in data.Keys.Where(k => Regex.IsMatch(k, @"^layer\d+$")))
            yield return new BoardLayer(key, data.GetValueOrDefault("_kind" + key, "Прочее"),
                data[key], data.GetValueOrDefault("_size" + key, ""));
    }

    public static IEnumerable<(string Key, string Name, string Id)> Resolve(Map data, XElement prefs, XElement options)
    {
        var catalog = Read(prefs);
        foreach (var layer in Layers(data))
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
                entry = catalog.FirstOrDefault(e => e.Kind == layer.Kind && e.Id == choice);

            var caption = entry?.Caption ?? Templates.Material(prefs, layer.Kind, layer.Material, layer.Thickness);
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

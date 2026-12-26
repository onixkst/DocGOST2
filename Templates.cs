static class Templates
{
    public static readonly Dictionary<string, string> Captions = new()
    {
        ["Specification"] = "{группа} {имя} {документ} {поставщик}",
        ["Perechen"] = "{имя} {документ} {поставщик}",
        ["Vedomost"] = "{имя}"
    };

    public static string Caption(XElement prefs, int index, XElement part, string document, string supplier)
    {
        var key = Kinds[index];
        var pattern = prefs.Element("Captions").A(key, Captions[key]);
        string value = pattern.Replace("{группа}", part.A("group"))
            .Replace("{имя}", part.A("name"))
            .Replace("{документ}", document)
            .Replace("{поставщик}", supplier);
        return Regex.Replace(value.Trim(), @"[ \t]+", " ");
    }

    public static readonly Dictionary<string, string> Materials = new()
    {
        ["Ядро"] = "Стеклотекстолит {материал} {толщина}",
        ["Препрег"] = "Препрег {материал} {толщина}",
        ["Фольга"] = "Фольга медная {толщина}",
        ["Маска"] = "Маска {материал} {толщина}",
        ["Прочее"] = "{материал} {толщина}"
    };

    public static string MaterialType(string kind) => kind == "Ядро" ? "Стеклотекстолит" : kind;

    public static string Pattern(XElement prefs, string kind)
    {
        var pattern = prefs.Element("Materials").A(kind, Materials[kind]);
        if (kind == "Ядро" && pattern == "Ядро {материал} {толщина}")
            return Materials[kind];
        return pattern;
    }

    public static string Material(XElement prefs, string kind, string material, string thickness, Cladding? clad = null)
    {
        var pattern = Pattern(prefs, kind);
        if (kind == "Ядро" && pattern == Materials[kind])
        {
            pattern = clad switch
            {
                Cladding.Top or Cladding.Bottom => "Стеклотекстолит односторонне фольгированный {материал} {толщина}",
                Cladding.Both => "Стеклотекстолит двусторонне фольгированный {материал} {толщина}",
                _ => pattern
            };
        }
        var value = pattern.Replace("{материал}", material).Replace("{толщина}", thickness);
        return Regex.Replace(value.Trim(), @"\s+", " ");
    }

    public static XElement Item(string format, string code, string name, string note = "")
    {
        return new XElement("Item", new XAttribute("format", format), new XAttribute("code", code),
            new XAttribute("name", name), new XAttribute("note", note));
    }

    public static XElement List(XElement prefs, int index)
    {
        var saved = prefs?.Element("Templates")?.Element(Kinds[index]);
        if (saved != null)
            return new XElement(saved);

        var list = new XElement(Kinds[index]);
        if (index < 2)
            list.Add(Item("А2", "СБ", "Сборочный чертёж"));
        if (index == 0)
        {
            list.Add(Item("А4", "ПЭ3", Names[2]));
            list.Add(Item("А3", "ВП", Names[3]));
        }
        return list;
    }

    public static void Fill(XElement project, XElement prefs, string product, string board)
    {
        foreach (int i in new[] { 0, 1, 4, 5 })
        {
            string number = BoardDocument(i) ? board : product;
            int order = 0;
            foreach (var item in List(prefs, i).Elements("Item"))
            {
                string code = item.A("code");
                string origin = "template:" + order++;
                if (i < 2)
                {
                    origin = code switch
                    {
                        "СБ" => "AssemblyDrawing",
                        "ПЭ3" => Kinds[2],
                        "ВП" => Kinds[3],
                        _ => origin
                    };
                }
                var row = new XElement("Row", new XAttribute("origin", origin));
                if (i < 2)
                {
                    row.SetAttributeValue("section", 1);
                    row.SetAttributeValue("format", item.A("format"));
                }
                row.SetAttributeValue("code", code);
                row.SetAttributeValue("name", item.A("name"));
                row.SetAttributeValue("note", item.A("note"));
                SetNumber(row, number);
                project.Doc(i).Add(row);
            }
        }
    }

    public static void SetNumber(XElement row, string number)
    {
        var code = row.A("code", row.A("origin") == "AssemblyDrawing" ? "СБ" : "");
        var designation = string.IsNullOrWhiteSpace(number) ? "" : Model.Code(number) + code;
        row.SetAttributeValue("designation", designation);
        row.SetAttributeValue("baseline", string.Join("¦", row.Attributes()
            .Where(a => a.Name != "baseline").Select(a => a.Value)));
    }
}

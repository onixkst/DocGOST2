static class Checks
{
    static void TestCatalog(XElement prefs, Import.Source source, XElement options, string altium, Action<bool, string> check)
    {
        var local = new XElement(prefs);
        var choices = new XElement(options);
        var core = new MaterialEntry("a", "Ядро", 0.8m, "Пробное ядро", "ТУ тест");
        var foil = new MaterialEntry("b", "Фольга", 0.035m, "Медь", "ГОСТ тест");
        var other = core with
        {
            Id = "c",
            Name = "Второе ядро"
        };
        var catalog = local.Child("MaterialCatalog");
        catalog.Add(core.Xml(), foil.Xml(), (core with
        {
            Id = "d",
            Kind = "Препрег"
        }).Xml());
        check(MaterialCatalog.Millimeters("35 мкм") == 0.035m && MaterialCatalog.Millimeters("0,8 мм") == 0.8m &&
            MaterialCatalog.Millimeters("31.496mil") == 0.8m && MaterialCatalog.Millimeters("не задано") == 0, "Catalog units");
        var profile = new XElement("Profile");
        XElement Pcb() => Import.Build(source, profile, local, null, choices).First().Doc(1);
        var auto = Pcb();
        check(auto.Elements().Any(r => r.A("name") == core.Caption) &&
            auto.Elements().Any(r => r.A("name") == foil.Caption), "Catalog auto and standards");
        catalog.Add(other.Xml());
        check(!Pcb().Elements().Any(r => r.A("name") == core.Caption), "No arbitrary duplicate selection");
        var layer = MaterialCatalog.Layers(source.Variables).Single(l => l.Kind == "Ядро");
        layer.Remember(choices, "c");
        check(Pcb().Elements().Any(r => r.A("name") == other.Caption), "Manual selection");
        check((layer with
        {
            Thickness = "800 мкм"
        }).Selection(choices) == "c", "Remember equivalent thickness");
        check((layer with
        {
            Thickness = "0.9 мм"
        }).Selection(choices) == "", "Invalidate changed layer");
        var copper = MaterialCatalog.Layers(source.Variables).Single(l => l.Kind == "Фольга");
        copper.Remember(choices, "template");
        check(!Pcb().Elements().Any(r => r.A("name") == foil.Caption), "Explicit fallback");
        choices.Add(new XElement("AdditionalMaterial", new XAttribute("id", "c")));
        check(Pcb().Elements().Single(r => r.A("name") == other.Caption).N("quantity") == 2, "Additional materials");
        File.AppendAllText(Path.ChangeExtension(altium, ".PcbDoc"), "|V9_STACK_LAYER1_DIELHEIGHT=31.496mil|V9_STACK_LAYER2_COPTHICK=35um|");
        catalog.Elements().Single(e => e.A("id") == "c").Remove();
        var board = Import.Load(altium, profile, local).First().Doc(1);
        check(board.Elements().Any(r => r.A("name") == core.Caption) && board.Elements().Any(r => r.A("name") == foil.Caption), "Altium mil and um");
    }

    static void Check222(string folder, Action<bool, string> check)
    {
        var prefs = new XElement("Preferences");
        prefs.Child("Materials").SetAttributeValue("Ядро", "Ядро {материал} {толщина}");
        check(Templates.Material(prefs, "Ядро", "FR4", "1 мм") == "Стеклотекстолит FR4 1 мм", "Migrate old template");
        var data = new Dictionary<string, string>();
        void StackLayers(params string[] types)
        {
            data.Clear();
            for (int i = 0; i < types.Length; i++)
            {
                var key = "layer" + (i + 1);
                data[key] = "";
                data["_kind" + key] = types[i];
                data["_size" + key] = types[i] == "Фольга" ? "35 мкм" : "0,8 мм";
            }
        }
        XElement Choices(params Cladding[] answers)
        {
            var options = new XElement("ImportOptions");
            int i = 0;
            foreach (var core in MaterialCatalog.Layers(data).Where(l => l.Kind == "Ядро"))
                core.SetCladding(options, answers[i++]);
            return options;
        }
        string[] Foil(XElement options) => MaterialCatalog.BillLayers(data, options)
            .Where(l => l.Kind == "Фольга").Select(l => l.Key).ToArray();

        StackLayers("Фольга", "Ядро", "Фольга");
        check(Foil(Choices(Cladding.Both)).Length == 0 && Foil(Choices(Cladding.None)).Length == 2, "Two-sided copper accounting");
        check(Foil(null).Length == 2, "No automatic changes to old imports");
        check(Foil(Choices(Cladding.Top)).SequenceEqual(["layer3"]), "Top cladding keeps bottom foil");
        check(Foil(Choices(Cladding.Bottom)).SequenceEqual(["layer1"]), "Bottom cladding keeps top foil");
        var single = new MaterialEntry("one", "Ядро", 0.8m, "FR4", "") { CopperSides = 1 };
        var layer = MaterialCatalog.BillLayers(data, Choices(Cladding.Top)).Single(l => l.Kind == "Ядро");
        check(layer.Compatible(MaterialEntry.FromXml(single.Xml())) &&
            !layer.Compatible(single with
            {
                CopperSides = 2
            }), "Single-sided catalog match");
        var chosen = Choices(Cladding.Both);
        var saved = New();
        saved.Add(new XElement(chosen));
        string path = Path.Combine(folder, "clad.DocGOST2");
        Save(saved, path);
        check(Foil(Read(path).Element("ImportOptions")).Length == 0, "Persist cladding");
        data["_sizelayer2"] = "1.5 мм";
        check(Foil(chosen).Length == 2, "Recheck changed core");
        StackLayers("Фольга", "Препрег", "Фольга", "Ядро", "Фольга", "Препрег", "Фольга");
        check(Foil(Choices(Cladding.Both)).SequenceEqual(["layer1", "layer7"]), "Keep external copper");
        StackLayers("Фольга", "Ядро", "Фольга", "Препрег", "Фольга", "Ядро", "Фольга");
        check(Foil(Choices(Cladding.Both, Cladding.None)).SequenceEqual(["layer5", "layer7"]), "Mixed cladding");
        check(Foil(Choices(Cladding.Top, Cladding.Bottom)).SequenceEqual(["layer3", "layer5"]), "Independent core faces");
        StackLayers("Ядро");
        check(Foil(Choices(Cladding.Bottom)).Length == 1, "Missing upper foil thickness");
        check(Foil(Choices(Cladding.None)).Length == 2 && Foil(Choices(Cladding.Both)).Length == 0, "Unspecified copper thickness");
        data["_copperCount"] = "1";
        check(Foil(Choices(Cladding.None)).Length == 1, "Single-sided foil");
        data.Clear();
        data["_hasBoard"] = "true";
        var manual = new XElement("ImportOptions");
        MaterialCatalog.UnspecifiedCore.SetCladding(manual, Cladding.None);
        check(Foil(manual).Length == 2 && Foil(null).Length == 0, "Missing stack");
        var altium = Path.Combine(folder, "foil.PrjPcb");
        File.WriteAllText(altium, "[Document1]\nDocumentPath=foil.PcbDoc\n[Document2]\nDocumentPath=sample.SchDoc\n");
        File.WriteAllText(Path.ChangeExtension(altium, "PcbDoc"),
            "|V9_STACK_LAYER1_COPTHICK=35um|V9_STACK_LAYER1_DIELTYPE=2|V9_STACK_LAYER2_COPTHICK=18um|V9_STACK_LAYER2_DIELTYPE=1|V9_STACK_LAYER3_COPTHICK=18um|V9_STACK_LAYER3_DIELTYPE=2|V9_STACK_LAYER4_COPTHICK=35um|");
        var source = Import.Scan(altium);
        data = source.Variables;
        var board = Import.Build(source, new XElement("Profile"), prefs, null, Choices(Cladding.Both)).First();
        var copper = board.Doc(1).Elements("Row").Single(r => r.A("name").StartsWith("Фольга"));
        check(copper.N("quantity") == 2 && copper.A("name").Contains("035"), "Altium adjacent foils only");
        var plain = Import.Build(source, new XElement("Profile"), prefs, null, Choices(Cladding.None)).First();
        foreach (var change in Import.Diff(plain, board).ToList())
            change.Apply();
        check(!Import.Diff(plain, board).Any(), "Reimport without duplicate copper");
    }

    static void Check221(string folder, Action<bool, string> check)
    {
        var defaults = MaterialCatalog.ImportFile(MaterialCatalog.DefaultPath);
        check(defaults.Count == 31 && defaults.All(e => e.Standard != ""), "Default catalog");
        var prefs = new XElement("Preferences");
        var local = new MaterialEntry("local", "Ядро", 1.2m, "Пример", "ТУ");
        prefs.Child("MaterialCatalog").Add(local.Xml());
        MaterialCatalog.Initialize(prefs);
        var entries = MaterialCatalog.Read(prefs);
        check(entries.Count == 32 && entries.First() == local, "Preserve custom materials");
        prefs.Element("MaterialCatalog").RemoveNodes();
        MaterialCatalog.Initialize(prefs);
        check(!MaterialCatalog.Read(prefs).Any(), "Keep intentionally empty catalog");
        string path = Path.Combine(folder, "materials-test.xml");
        Save(MaterialCatalog.Export(entries), path);
        var copy = MaterialCatalog.ImportFile(path);
        check(entries.SequenceEqual(copy) && MaterialCatalog.Merge(copy, defaults) == 0, "Catalog round trip and deduplication");
        Save(MaterialCatalog.Export([local, local]), path);
        try
        {
            MaterialCatalog.ImportFile(path);
            throw new Exception("Duplicate catalog ID accepted");
        }
        catch (InvalidDataException)
        {
            check(true, "Reject damaged catalog");
        }
        foreach (int i in new[] { 0, 1 })
        {
            var project = New();
            var row = new XElement("Row", new XAttribute("name", "Первая\nВторая\nТретья"));
            project.Doc(i).Add(row);
            using var normal = new Layout(project, i);
            using var wider = new Layout(project, i, 7.5);
            check(normal.NameWidth == 63 && normal.DesignationWidth == 70 &&
                wider.NameWidth == 70.5 && wider.DesignationWidth == 62.5, "Specification widths " + i);
            check(normal.NameWarnings().Single().Contains("строка 1"), "Three-line warning " + i);
            row.SetAttributeValue("name", "Стеклотекстолит фольгированный FR-4-35-1.2 ТУ12312131212");
            check(normal.NameWarnings().Any() == (normal.Wrap(row.A("name"), 63, 3.5).Length >= 3), "Automatic wrapping " + i);
            wider.Plan();
            check(wider.Render().Length > 0, "Wider PDF " + i);
            row.SetAttributeValue("name", "Раз\nДва");
            check(!normal.NameWarnings().Any(), "No warning on two lines " + i);
            project.Config(i).SetAttributeValue("wrap", "NextRow");
            row.SetAttributeValue("name", "Раз\nДва\nТри");
            using var split = new Layout(project, i);
            check(!split.NameWarnings().Any(), "Next row wrap " + i);
        }
    }

    static void Check22(string folder, XElement prefs, string altium, XElement options, Action<bool, string> check)
    {
        string basePath = Path.Combine(folder, "stack-test");
        var templates = new XElement(prefs);
        templates.Child("Templates").Add(new XElement(Kinds[5], Templates.Item("", "СБ", "Плата")));
        templates.Child("Materials").SetAttributeValue("Ядро", "Основа {материал} {толщина}");
        File.WriteAllText(basePath + ".kicad_pro", "{}");
        File.WriteAllText(basePath + ".kicad_sch", """
            (kicad_sch (symbol (lib_id "Device:R") (property "Reference" "R1") (property "Value" "1k")))
            """);
        File.WriteAllText(basePath + ".kicad_pcb", """
            (kicad_pcb (layers (0 "F.Cu" signal) (1 "In1.Cu" power) (31 "B.Cu" signal))
              (setup (stackup (layer "F.Cu" (type "copper") (thickness 0.035))
                (layer "dielectric 1" (type "core") (material "FR4") (thickness 0.8))
                (layer "dielectric 2" (type "prepreg") (material "1080") (thickness 0.2)))))
            """);
        var profile = new XElement("Profile");
        templates.Child("Captions").SetAttributeValue("Perechen", "Тест {имя}");
        var source = Import.Scan(basePath + ".kicad_pro");
        var project = Import.Build(source, profile, templates, null, options).First();
        check(project.Doc(0).Elements().Single(r => r.A("origin") == "pcb").N("section") == 3, "Three copper layers");
        check(project.Doc(2).Elements().Any(r => r.A("name").StartsWith("Тест")), "Component template");
        var drawing = project.Doc(1).Elements("Row").First();
        check(drawing.A("designation") == options.A("pcb") + "СБ" && drawing.N("section") == 1, "PCB assembly drawing");
        check(project.Graph(5, "2").A("value") == options.A("pcb") + "ВН" &&
            project.Doc(5).Element("Row").A("designation") == options.A("pcb") + "СБ", "Separate PCB list and template");
        var materials = project.Doc(1).Elements().Select(row => row.A("name")).ToList();
        check(materials.Contains("Основа FR4 0.8 мм") && materials.Contains("Препрег 1080 0.2 мм")
            && materials.Contains("Фольга медная 0.035 мм"), "KiCad layer templates");
        check(!Import.Diff(project, new XElement(project)).Any(), "Idempotent template import");
        var pcbFile = Path.Combine(folder, "sample.PcbDoc");
        File.AppendAllText(altium, "[Document2]\nDocumentPath=sample.PcbDoc\n");
        File.WriteAllText(pcbFile, "|V9_STACK_LAYER1_DIELTYPE=1|V9_STACK_LAYER1_DIELMATERIAL=FR4|V9_STACK_LAYER2_DIELTYPE=2|");
        var ad = Import.Load(altium, profile, templates).First();
        check(ad.Doc(0).Elements().Single(r => r.A("origin") == "pcb").N("section") == 3, "Altium multilayer assembly");
        check(ad.Doc(1).Elements().Any(r => r.A("name") == "Основа FR4"), "Altium material template");

        TestCatalog(templates, source, options, altium, check);
        var test = New();
        foreach (int i in new[] { 0, 1, 2 })
        {
            foreach (int section in new[] { 1, 3 })
            {
                if (i == 2)
                    test.Doc(i).Add(new XElement("Row", new XAttribute("name", "Группа"), new XAttribute("underlined", true)));
                test.Doc(i).Add(new XElement("Row", new XAttribute("name", "Деталь"), new XAttribute("designator", "R1"), new XAttribute("section", section)));
            }
            using var layout = new Layout(test, i);
            int next = i == 2 ? 2 : 4;
            foreach (int gap in new[] { 1, 2, 0 })
            {
                if (gap == 2)
                    test.Child("Settings").SetAttributeValue("sectionGap", gap);
                if (gap == 0)
                    test.Config(i).SetAttributeValue("sectionGap", gap);
                layout.Plan();
                var page = layout.Pages.First();
                check(page.Skip(next).Take(gap).All(line => line == null) && page[next + gap] != null,
                    $"Document {i}, separator {gap}");
            }
            test.Child("Settings").Attribute("sectionGap")?.Remove();
        }

        var grouped = New();
        foreach (var group in new[] { "Конденсатор", "Микросхема" })
            grouped.Doc(2).Add(new XElement("Row", new XAttribute("group", group), new XAttribute("designator", "D1")));
        using var legacyList = new Layout(grouped, 2);
        legacyList.Plan();
        check(legacyList.Pages[0].Count == 3 && legacyList.Pages[0][1] == null, "Legacy group separator");

        var previous = new XElement(project);
        previous.Doc(5).Remove();
        previous.Config(5).Remove();
        previous.Stamp(5).Remove();
        EnsureBoardList(previous);
        check(previous.Graph(5, "2").A("value") == options.A("pcb") + "ВН" &&
            !previous.Config(5).B("exportEnabled", true), "Board list migration");
        var notes = New();
        for (int j = 0; j < 19; j++)
            notes.Doc(1).Add(new XElement("Row"));
        notes.Doc(1).Add(new XElement("Note", "Текст"));
        using var spec = new Layout(notes, 1);
        spec.Plan();
        check(spec.Pages.Count == 2 && spec.Pages[1][3].Note && spec.Pages[1][4].Note, "No orphan note heading");
        notes.Config(1).SetAttributeValue("notesGap", 1);
        spec.Plan();
        check(spec.Pages.Count == 1 && spec.Pages[0][20].Note, "Override notes offset");
        notes.Config(1).SetAttributeValue("notesGap", 3);
        notes.Doc(1).Add(new XElement("Note", string.Join("\n", Enumerable.Repeat("X", 60))));
        spec.Plan();
        check(spec.Pages.SelectMany(page => page).Count(line => line?.Note == true) == 62, "Long notes without loss");
        var file = Path.Combine(folder, "АБВГ.123456.000");
        var workspace = new Workspace();
        workspace.Reset(project, "");
        workspace.Write(file);
        check(workspace.FileName == file + ".DocGOST2" && Read(workspace.FileName).Doc(5).HasElements, "Save As with omitted extension");
    }

    public static void Run(string folder)
    {
        void Check(bool ok, string message)
        {
            if (!ok)
                throw new Exception(message);
            Console.WriteLine("OK " + message);
        }

        Check(Import.FormatReferences(["R1", "R2", "R3"]) == "R1-R3", "Consecutive references");
        Check(Import.FormatReferences(["R1", "R3", "R4"]) == "R1, R3, R4", "Nonconsecutive references");
        Check(Import.FormatReferences(["R1", "C2", "R3"]) == "R1, C2, R3", "Mixed reference prefixes");
        Check(Import.FormatReferences(["R1", "R2"]) == "R1, R2", "Pair of references");

        var prefs = XElement.Load(Path.Combine(DataDir, "defaults.xml"));
        var p = Read(Path.Combine(folder, "TEST.docGOST"));
        var sample = Read("source/TEST.v2.DocGOST");
        for (int i = 0; i < 5; i++)
        {
            var rows = p.Doc(i).Elements("Row").ToArray();
            var expected = sample.Doc(i).Elements("Row").ToArray();
            Check(rows.Length == expected.Length, Names[i] + " " + rows.Length);
            for (int j = 0; j < rows.Length; j++)
                foreach (var a in expected[j].Attributes())
                {
                    var k = a.Name.LocalName;
                    var v = k == "designation" ? Code(a.Value) : a.Value;
                    if (rows[j].A(k) != v)
                        throw new Exception("Diff " + i + " " + j + " " + k + " " + rows[j].A(k) + " / " + v);
                }
        }

        var recoveryDir = Directory.CreateDirectory(Path.Combine(folder, "restore-tests", Guid.NewGuid().ToString("N"))).FullName;
        var testPath = Path.Combine(recoveryDir, "demo.DocGOST2");
        Check(ProjectPath("Модуль.") == "Модуль.DocGOST2", "Trailing dot after rename");
        Check(ProjectPath("Модуль") == "Модуль.DocGOST2", "Default project extension");
        Check(ProjectPath("Модуль.docGOST") == "Модуль.DocGOST2", "Replace legacy extension");
        Check(ProjectPath("Модуль.DocGOST2") == "Модуль.DocGOST2", "No duplicate extension");
        Check(ProjectPath("АБВГ.123456.000") == "АБВГ.123456.000.DocGOST2", "Preserve designation");
        var prefPath = Path.Combine(recoveryDir, "settings-test.xml");
        var appDir = Directory.CreateDirectory(Path.Combine(recoveryDir, "app")).FullName;
        var userDir = Directory.CreateDirectory(Path.Combine(recoveryDir, "user")).FullName;
        Workspace Session(string app = null)
        {
            var session = new Workspace(app ?? appDir, userDir) { PreferencesFile = prefPath, Preferences = File.Exists(prefPath) ? XElement.Load(prefPath) : new XElement(prefs) };
            session.Reset(new XElement(p), testPath);
            return session;
        }
        var variantSession = Session();
        variantSession.Project.Attribute("variant")?.Remove();
        var alternate = new XElement("Project", new XAttribute("variant", "0"));
        variantSession.Project.Child("Variants").Add(alternate);
        variantSession.Switch(alternate);
        var main = variantSession.Project.Child("Variants").Elements("Project").Single();
        Check(main.VariantName() == "Основное" && variantSession.Project.VariantName() == "0", "Main variant button");
        main.SetAttributeValue("variant", "   ");
        variantSession.Switch(main);
        Check(variantSession.Project.VariantName() == "Основное", "Whitespace variant name");

        var legacySession = Session();
        var legacyPath = Path.Combine(recoveryDir, "previous.DocGOST2");
        Save(new XElement("Project", new XAttribute("formatVersion", "2")), legacyPath + ".autosave");
        legacySession.Reset(new XElement(p), legacyPath);
        Check(legacySession.CanRestore() && legacySession.Recovery == legacyPath + ".autosave", "Find previous recovery location");
        var first = Session();
        Check(Path.GetDirectoryName(first.Recovery) == appDir, "Recovery beside executable");
        var other = Session();
        other.Reset(new XElement(p), Path.Combine(recoveryDir, "other", "demo.DocGOST2"));
        Check(first.Recovery != other.Recovery, "Same project name in separate folders");
        other.Reset(new XElement(p), "");
        Check(other.Recovery == Path.Combine(appDir, "untitled.autosave"), "Untitled beside executable");
        // Файл вместо каталога имитирует недоступную папку программы.
        var blocked = Path.Combine(recoveryDir, "blocked");
        File.WriteAllText(blocked, "");
        for (int pass = 0; pass < 2; pass++)
        {
            var fallback = Session(blocked);
            fallback.Reset(new XElement(p), "");
            fallback.Project.SetAttributeValue("example", Guid.NewGuid());
            fallback.Autosave();
        }
        var untitled = Path.Combine(userDir, "untitled.autosave");
        Check(File.Exists(untitled) && File.Exists(untitled + ".bak"), "Fallback autosave and backup");
        other.Reset(new XElement(p), "");
        Check(other.CanRestore() && other.Recovery == untitled, "Recover fallback after restart");
        Check(!first.Autosave(), "Untouched document not autosaved");
        first.Project.SetAttributeValue("example", Guid.NewGuid());
        Check(first.Autosave() && !first.Autosave(), "Autosave only after changes");
        var restart = Session();
        Check(restart.CanRestore(), "Recovery after interruption");
        restart.HideCopy();
        Check(!Session().CanRestore() && File.Exists(first.Recovery), "Hidden copy retained without repeated prompt");
        restart.Project.SetAttributeValue("example", Guid.NewGuid() + "-new");
        restart.Autosave();
        Check(File.Exists(first.Recovery + ".bak"), "Backup beside executable");
        var next = Session();
        Check(next.CanRestore(), "Newer copy remains eligible");
        next.Restore();
        Check(next.Dirty && XNode.DeepEquals(next.Project, restart.Project), "Restore exact changes");
        next.FinishSession();
        Check(!Session().CanRestore(), "Normal close suppresses prompt");
        var xml = Path.Combine(folder, "roundtrip.DocGOST2");
        Save(p, xml);
        var copyPath = AvailableProjectPath(Path.ChangeExtension(xml, ".DocGOST"));
        Check(IsProjectPath(copyPath) && !File.Exists(copyPath), "Keep existing converted project");
        Check(XNode.DeepEquals(p, Read(xml)), "XML");
        var path = Directory.GetFiles(Path.Combine(folder, "board"), "*.kicad_pro").Single();
        var scan = Import.Scan(path);
        string[] wanted = ["Reference", "NAME", "DOC", "COMMENT", "Value"];
        Check(wanted.All(k => scan.Fields.Contains(k)), "BOM property list");
        var selection = new XElement("KiCadBom", new XAttribute("project", Path.GetFileName(path)), new XAttribute("reference", "Reference"), new XAttribute("componentName", "NAME"), new XAttribute("document", "DOC"), new XAttribute("note", "Value"), new XAttribute("supplier", ""));
        var mapped = Import.Build(scan, new XElement("Profile", new XAttribute("name", "Test")), prefs, selection).First();
        var c7 = mapped.Child("Parts").Elements().Single(e => e.A("id") == "C7");
        Check(c7.A("name") == "GRM188R71E105KA12D" && c7.A("document") == "Murata" && c7.A("note") == "1u" && c7.A("supplier") == "", "BOM selection");
        var importOptions = new XElement("ImportOptions", new XAttribute("number", "АБВГ.468361.003"), new XAttribute("pcb", "ЯМУИ.758724.001"));
        var supplierMap = new XElement(selection);
        supplierMap.SetAttributeValue("supplier", "DOC");
        var without = Import.Build(scan, new XElement("Profile"), prefs, supplierMap, importOptions).First();
        Check(without.Doc(0).Elements().Single(r => r.A("origin") == "pcb").N("section") == 4, "Two-layer detail");
        Check(!without.Config(1).B("exportEnabled", true) && without.Config(0).B("exportEnabled"), "Two-layer PCB unchecked");
        Check(Enumerable.Range(0, 5).All(i => without.Graph(i, "2").A("value") == (i == 1 ? "ЯМУИ.758724.001" : "АБВГ.468361.003" + Codes[i])) && Enumerable.Range(1, 4).All(i => without.Graph(i, "25").A("value") == "АБВГ.468361.003"), "All project and PCB stamps");
        Check(without.Doc(0).Elements().Single(r => r.A("origin") == "pcb").A("designation") == "ЯМУИ.758724.001", "Board designation");
        XElement FindRow(XElement project, int i) => project.Doc(i).Elements().Single(r => r.A("origin") == "C7");
        Check(!FindRow(without, 0).A("name").Contains("Murata") && !FindRow(without, 2).A("name").Contains("Murata") && FindRow(without, 3).A("supplier") == "Murata", "Supplier in VP only");
        importOptions.SetAttributeValue("appendSupplier", true);
        scan.Variables["TestNumber"] = "НОМЕ.123456.001";
        importOptions.SetAttributeValue("numberField", "TestNumber");
        var withSupplier = Import.Build(scan, new XElement("Profile"), prefs, supplierMap, importOptions).First();
        Check(FindRow(withSupplier, 0).A("name").EndsWith(" Murata") && FindRow(withSupplier, 2).A("name").EndsWith(" Murata") && !FindRow(withSupplier, 3).A("name").Contains("Murata") && FindRow(withSupplier, 3).A("supplier") == "Murata", "Supplier in both captions and VP column");
        foreach (var change in Import.Diff(without, withSupplier).ToArray())
            change.Apply();
        Check(without.Graph(2, "2").A("value") == "НОМЕ.123456.001ПЭ3" && without.Graph(1, "25").A("value") == "НОМЕ.123456.001", "Variable designation on reimport");
        var assembly = without.Doc(0).Elements("Row").First();
        Check(assembly.A("name") == "Сборочный чертёж" && assembly.A("designation") == "НОМЕ.123456.001СБ" && assembly.A("section") == "1", "Assembly drawing on import");
        var upgraded = new XElement(without);
        Import.SetBoardType(upgraded, "true");
        Check(upgraded.Config(1).B("exportEnabled"), "Enable specification when layer count increases");
        var previous = new XElement(without);
        previous.Doc(0).Elements("Row").First().Remove();
        foreach (var change in Import.Diff(previous, without).ToList())
            change.Apply();
        Check(previous.Doc(0).Elements("Row").First().A("origin") == "AssemblyDrawing", "Assembly drawing backfill");
        previous.Doc(0).Elements("Row").First().Attribute("origin").Remove();
        foreach (var change in Import.Diff(previous, without).ToList())
            change.Apply();
        Check(previous.Doc(0).Elements("Row").Count(e => e.A("designation").EndsWith("СБ")) == 1, "No duplicate manual assembly drawing");
        var mappedPath = Path.Combine(folder, "mapped.DocGOST2");
        Save(mapped, mappedPath);
        Check(XNode.DeepEquals(Read(mappedPath).Element("KiCadBom"), selection), "BOM saved selection");
        selection.SetAttributeValue("componentName", "Value");
        selection.SetAttributeValue("note", "COMMENT");
        var changedMap = Import.Build(scan, new XElement("Profile"), prefs, selection).First();
        var remapped = changedMap.Child("Parts").Elements().Single(e => e.A("id") == "C7");
        Check(remapped.A("name") == "1u" && remapped.A("note") == "", "BOM remap empty comment");
        var board = Import.Load(path, new XElement("Profile"), prefs).First();
        Save(board, Path.Combine(folder, "board.DocGOST2"));
        Check(board.Element("Parts").Elements().Count() == 32 && board.Element("Parts").Elements().Count(e => e.B("dnp")) == 13, "KiCad 32 / DNP 13");
        var incoming = new XElement(board);
        var changed = incoming.Doc(2).Elements().First(e => e.A("origin") == "FB1-FB12");
        changed.SetAttributeValue("baseline", "updated");
        changed.SetAttributeValue("name", "updated");
        var manual = board.Doc(2).Elements().First(e => e.A("origin") == "FB1-FB12");
        manual.SetAttributeValue("edited", true);
        var conflict = Import.Diff(board, incoming).Single();
        Check(conflict.Conflict && manual.A("name") != "updated", "Conflict");
        var old = Path.Combine(folder, "roundtrip.DocGOST2");
        Save(board, old, true);
        Check(XNode.DeepEquals(p, Read(old + ".bak")), "backup");
        Save(p, old);
        Check(!Import.Diff(board, new XElement(board)).Any(), "repeat");
        var ad = Path.Combine(folder, "sample.PrjPcb");
        File.WriteAllText(ad, "[Document1]\nDocumentPath=sample.SchDoc\n[ProjectVariant1]\nDescription=Резерв\nVariation1=Designator=R1|UniqueId=A|Kind=1\n");
        File.WriteAllText(Path.Combine(folder, "sample.SchDoc"), "|RECORD=1|CURRENTPARTID=1|RECORD=34|TEXT=R1|NAME=Designator|RECORD=41|TEXT=10k|NAME=Comment|");
        var variants = Import.Load(ad, new XElement("Profile"), prefs);
        Check(variants.Count == 2 && variants[0].Doc(2).HasElements && !variants[1].Doc(2).HasElements, "Altium synthetic");
        Check221(folder, Check);
        Check22(folder, prefs, ad, importOptions, Check);
        Check222(folder, Check);
        var exact = New();
        for (int j = 0; j < 52; j++)
            exact.Doc(2).Add(new XElement("Row"));
        using var check = new Layout(exact, 2);
        check.Plan();
        Check(check.Pages.Count == 2, "Exact page boundary");
        exact.Config(2).SetAttributeValue("nextBottom", 29);
        try
        {
            check.Plan();
            throw new Exception("Invalid reserves accepted");
        }
        catch (InvalidDataException)
        {
            Check(true, "Invalid reserves");
        }

        var schematic = Path.Combine(folder, "sample.SchDoc");
        var records = File.ReadAllText(schematic).Replace("|RECORD=", "\n|RECORD=").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        File.Delete(schematic);
        using (var root = OpenMcdf.RootStorage.Create(schematic))
        using (var stream = root.CreateStream("FileHeader"))
        using (var writer = new BinaryWriter(stream))
        {
            foreach (var record in records)
            {
                var bytes = System.Text.Encoding.UTF8.GetBytes(record + "\0");
                writer.Write(bytes.Length);
                writer.Write(bytes);
            }
        }

        var ole = Import.Load(ad, new XElement("Profile"), prefs);
        Check(ole.Count == 2 && ole[0].Child("Parts").Element("Part").A("name") == "10k" && ole[1].Child("Parts").Element("Part").B("dnp"), "Altium OLE synthetic");
        var files = new List<(string, byte[])>();
        foreach (var project in new[]
        {
            p,
            sample,
            board
        }

        )
        {
            for (int i = 0; i < Kinds.Length; i++)
            {
                using var l = new Layout(project, i);
                l.Plan();
                var data = l.Render();
                Console.WriteLine(Names[i] + " " + l.Count + " " + string.Join(",", l.Warnings.Distinct().Take(2)));
                if (project == p)
                {
                    files.Add((Names[i], data));
                    File.WriteAllBytes(Path.Combine(folder, "new" + i + ".pdf"), data);
                }
            }
        }

        File.WriteAllBytes(Path.Combine(folder, "all.pdf"), Layout.Combine(files));
        // The archive contains two sets of signatories for one bill of materials.
        var second = new XElement(p);
        foreach (var doc in new[]
        {
            0,
            2,
            3
        }

        )
        {
            foreach (var (key, val) in new[]
            {
                ("2", "ЯМУИ.468361.003" + Codes[doc]),
                ("11a", "Елисеев"),
                ("11b", "Плясунов"),
                ("11d", "Черепнева"),
                ("11e", "Ажовков"),
                ("9", "АО \"Октава\"")
            }

            )
                second.Graph(doc, key).SetAttributeValue("value", val);
            using var view = new Layout(second, doc);
            view.Plan();
            File.WriteAllBytes(Path.Combine(folder, "second" + doc + ".pdf"), view.Render());
        }

        Save(second, Path.Combine(folder, "second.DocGOST2"));
        var t = New();
        var c = t.Config(0);
        c.SetAttributeValue("firstTop", 1);
        c.SetAttributeValue("firstBottom", 2);
        c.SetAttributeValue("wrap", "NextRow");
        for (int j = 0; j < 19; j++)
            t.Doc(0).Add(new XElement("Row"));
        t.Doc(0).Add(new XElement("Note", "Пример"));
        using var a1 = new Layout(t, 0);
        a1.Plan();
        Check(a1.Pages.Count == 2 && a1.Pages[1].Take(3).All(line => line == null) && a1.Pages[1][3].Note, "Notes");
        t.Doc(0).Elements("Note").Remove();
        t.Doc(0).Elements("Row").Last().SetAttributeValue("name", string.Join("\n", Enumerable.Repeat("X", 6)));
        a1.Plan();
        Check(a1.Pages.Count == 2 && a1.Pages[1][0].Text[4] == "X", "Continuation");
        t.Graph(0, "1a").SetAttributeValue("value", new string('Ш', 300));
        try
        {
            a1.Plan();
            throw new Exception("Overflow");
        }
        catch (InvalidDataException)
        {
            Check(true, "Title");
        }
    }
}

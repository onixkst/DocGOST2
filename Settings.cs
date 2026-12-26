partial class Editor
{
    static int Number(TextBox t, int min = 0, int max = 10000)
    {
        if (!int.TryParse(t.Text, out var n) || n < min || n > max)
            throw new FormatException($"Введите целое число от {min} до {max}");
        return n;
    }

    static double Mm(TextBox t, double min = 0, double max = 30)
    {
        var n = Num(t.Text, -1);
        if (n < min || n > max)
            throw new FormatException($"Введите размер от {min} до {max} мм");
        return n;
    }

    async Task Notes()
    {
        var box = Input(string.Join("\n", D.Elements("Note").Select(e => e.Value)), 535);
        box.Height = 300;
        box.AcceptsReturn = true;
        box.TextWrapping = TextWrapping.Wrap;
        if (await Dialog("Примечания", Stack(Label("Каждая строка — новое примечание. Нумерация автоматическая."), box), "Сохранить", 620, 500))
        {
            w.Snapshot();
            D.Elements("Note").Remove();
            foreach (var t in box.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                D.Add(new XElement("Note", t));
        }
    }

    async Task CloneVariant()
    {
        var name = Input();
        if (!await Dialog("Новое исполнение", Field("Имя копии", name), "Создать", 600, 230) || string.IsNullOrWhiteSpace(name.Text))
            return;
        if (P.DescendantsAndSelf("Project").Any(x => x.VariantName() == name.Text))
            throw new FormatException("Исполнение уже существует");
        w.Snapshot();
        var x = new XElement(P);
        x.Element("Variants")?.Remove();
        x.SetAttributeValue("variant", name.Text);
        P.Child("Variants").Add(x);
        w.Switch(x);
        Refresh();
    }

    async Task StampDialog()
    {
        var x = new XElement(P);
        var sync = Check("Перенести общие реквизиты в остальные документы", false);
        var info = Label("");
        var box = Stack(sync, info);
        var edits = new Dictionary<string, TextBox>();
        string[] graphs = ["1a", "1b", "2", "9", "4a", "4b", "4c", "10", "11a", "11b", "11c", "11d", "11e", "14a", "15a", "16a", "19", "21", "22", "24", "25", "27", "28", "29", "30"];
        string[] labels = ["Наименование", "Вид документа", "Обозначение", "Организация", "Литера 1", "Литера 2", "Литера 3", "Должность", "Разработал", "Проверил", "Доп. подпись", "Нормоконтроль", "Утвердил", "Изменение", "Лист", "№ документа", "Инв. № подлинника", "Взамен инв. №", "Инв. № дубл.", "Справочный №", "Первое применение", "Знак заказчика", "Решение", "Решение", "Дополнительная графа"];
        for (int j = 0; j < graphs.Length; j++)
        {
            var g = graphs[j];
            var ed = Input(x.Graph(index, g).A("value"), 340);
            edits[g] = ed;
            box.Children.Add(Field(g + "   " + labels[j], ed));
        }

        void Validate()
        {
            try
            {
                x.Graph(index, "1a").SetAttributeValue("value", edits["1a"].Text);
                using var l = new Layout(x, index, NameExtra);
                info.Text = "Строк в графе 1а: " + l.Title().Length;
                info.Foreground = Brushes.SeaGreen;
            }
            catch (Exception e)
            {
                info.Text = e.Message;
                info.Foreground = Brushes.IndianRed;
            }
        }

        edits["1a"].TextChanged += (_, _) => Validate();
        Validate();
        if (!await Dialog("Основная надпись", box, "Сохранить", 690, 690))
            return;
        w.Snapshot();
        foreach (var (g, ed) in edits)
        {
            var v = g == "2" ? Code(ed.Text) : ed.Text;
            P.Graph(index, g).SetAttributeValue("value", v);
            if (g == "2")
            {
                string number = v;
                if (Codes[index] != "" && number.EndsWith(Codes[index]))
                    number = number[..^Codes[index].Length];
                for (int doc = 0; doc < Kinds.Length; doc++)
                {
                    if (BoardDocument(doc) != BoardDocument(index))
                        continue;
                    if (doc != index && sync.IsChecked != true && !(index == 1 && doc == 5))
                        continue;
                    foreach (var row in P.Doc(doc).Elements("Row"))
                    {
                        bool template = row.Attribute("code") != null && row.A("origin") != "";
                        if (!row.B("edited") && (template || row.A("origin") == "AssemblyDrawing"))
                            Templates.SetNumber(row, number);
                    }
                }
                if (index == 1)
                {
                    P.Graph(5, "2").SetAttributeValue("value", number == "" ? "" : number + "ВН");
                    foreach (var row in P.Doc(0).Elements("Row").Where(r => r.A("origin") == "pcb" && !r.B("edited")))
                        row.SetAttributeValue("designation", number);
                }
            }
            if (sync.IsChecked == true)
                for (int j = 0; j < Kinds.Length; j++)
                {
                    if (j == index || g == "1b")
                        continue;
                    if ((g == "2" || g == "1a") && BoardDocument(j) != BoardDocument(index))
                        continue;
                    var num = v;
                    if (g == "2" && Codes[index] != "" && v.EndsWith(Codes[index]))
                        num = v[..^Codes[index].Length];
                    P.Graph(j, g).SetAttributeValue("value", g == "2" && num != "" ? num + Codes[j] : v);
                }
        }

        Refresh();
    }

    async Task PageSettings()
    {
        var fmt = Select(["А4 • книжная", "А3 • альбомная"], C.A("paper") == "A3Landscape" ? 1 : 0);
        var start = Input(C.A("startPage", "1"));
        var height = Input(C.A("height"));
        var inheritedWrap = S.Element("WrapMode")?.Value == "NextRow" ? "на следующие строки" : "в одной ячейке";
        var wrap = Select(["Как в проекте — " + inheritedWrap, "Несколько строк в одной ячейке", "Продолжить в строках ниже"], C.A("wrap") switch
        {
            "NextRow" => 2,
            "MultiLineInCell" => 1,
            _ => 0
        });
        var reg = S.Child("RegistrationList");
        var inheritedReg = reg.B("addToList", true) ? "включён" : "отключён";
        var register = Select(["Как в проекте — " + inheritedReg, "Добавлять в конец документа", "Не добавлять в этот документ"], C.Attribute("register") == null ? 0 : C.B("register") ? 1 : 2);
        var threshold = Input(C.A("threshold"));
        var regHint = Label("", 13);
        threshold.Watermark = "Как в проекте — " + reg.N("startingFromPage", 1);
        void ExplainRegistration()
        {
            bool enabled = register.SelectedIndex == 0 ? reg.B("addToList", true) : register.SelectedIndex == 1;
            threshold.IsEnabled = enabled;
            var count = threshold.Text == "" ? reg.N("startingFromPage", 1).ToString() : threshold.Text;
            regHint.Text = !enabled ? "Листа регистрации изменений не будет." : count == "1"
                ? "Лист регистрации изменений будет добавлен даже к одностраничному документу."
                : $"Лист регистрации добавится, если основных листов не меньше {count}.";
        }
        register.SelectionChanged += (_, _) => ExplainRegistration();
        threshold.TextChanged += (_, _) => ExplainRegistration();
        ExplainRegistration();
        var pe = Check("ВН по образцу ПЭ3", C.B("likePE"));
        var actual = Label("");
        var box = Stack(Label(Names[index], 17), Field("Формат", fmt), Field("Номер первого листа", start), Field("Длинный текст", wrap), Label("«Как в проекте» следует общим настройкам в разделе «Настройки проекта». Остальные варианты действуют только для этого документа.", 13), Field("Высота строки, мм", height), actual, Field("Лист регистрации изменений", register), Field("Минимум основных листов", threshold), regHint, Label("Пустые поля высоты и резерва используют значения проекта.", 13));
        box.MaxWidth = 625;
        if (index >= 4)
            box.Children.Add(pe);
        var nums = new Dictionary<string, TextBox>();
        void Override(string key, string title, int defaultValue)
        {
            var input = Input(C.A(key));
            input.Watermark = "Как в проекте — " + S.N(key, defaultValue);
            nums[key] = input;
            box.Children.Add(Field(title, input));
        }
        if (index <= 2)
            Override("sectionGap", index == 2 ? "Между категориями, строк" : "Между разделами, строк", 1);
        if (index < 2)
            Override("notesGap", "Перед примечаниями, строк", 3);
        foreach (var pair in new[]
        {
            ("firstTop", "Первый лист • сверху"),
            ("firstBottom", "Первый лист • снизу"),
            ("nextTop", "Остальные • сверху"),
            ("nextBottom", "Остальные • снизу")
        }

        )
        {
            var t = Input(C.A(pair.Item1));
            t.Watermark = "Как в проекте — " + S.Element("ReserveRows").A(pair.Item1.EndsWith("Top") ? "top" : "bottom", "0");
            nums[pair.Item1] = t;
            box.Children.Add(Field(pair.Item2, t));
        }

        XElement Updated()
        {
            var x = new XElement(P);
            var cfg = x.Config(index);
            cfg.SetAttributeValue("paper", fmt.SelectedIndex == 0 ? "A4Portrait" : "A3Landscape");
            cfg.SetAttributeValue("startPage", Number(start, 1));
            cfg.SetAttributeValue("height", height.Text == "" ? null : Mm(height));
            cfg.SetAttributeValue("wrap", new string[] { null, "MultiLineInCell", "NextRow" }[wrap.SelectedIndex]);
            cfg.SetAttributeValue("register", register.SelectedIndex == 0 ? null : register.SelectedIndex == 1);
            cfg.SetAttributeValue("threshold", threshold.Text == "" ? null : Number(threshold, 1));
            foreach (var (k, t) in nums)
                cfg.SetAttributeValue(k, string.IsNullOrWhiteSpace(t.Text) ? null : Number(t, 0, 99));
            if (index >= 4)
                cfg.SetAttributeValue("likePE", pe.IsChecked);
            using var l = new Layout(x, index, NameExtra);
            actual.Text = $"Фактически   {l.Grid(true).height:0.###} мм / {l.Grid(false).height:0.###} мм";
            return cfg;
        }

        height.TextChanged += (_, _) =>
        {
            try
            {
                Updated();
            }
            catch (Exception e)
            {
                actual.Text = e.Message;
            }
        };
        Updated();
        if (await Dialog("Параметры листов", box, "Сохранить", 710, 730))
        {
            var cfg = Updated();
            w.Snapshot();
            C.ReplaceWith(new XElement(cfg));
            Refresh();
        }
    }

    async Task ProjectSettings()
    {
        var f = S.Child("Font");
        var path = Input(f.A("source"));
        var system = Check("Системный шрифт", f.B("isSystemFont"));
        var italic = Check("Наклон", f.B("italic", true));
        var fonts = Select(FontManager.Current.SystemFonts.Select(x => x.Name).Order().ToArray(), 0);
        fonts.SelectionChanged += (_, _) =>
        {
            path.Text = fonts.SelectedItem?.ToString();
            system.IsChecked = true;
        };
        var choose = Async("TTF / OTF", async () =>
        {
            var file = await Pick("Шрифт", "*.ttf", "*.otf");
            if (file != null)
            {
                path.Text = file;
                system.IsChecked = false;
            }
        });
        var h = Input(S.Element("RowHeight")?.Value ?? "0");
        var top = Input(S.Element("ReserveRows").A("top", "0"));
        var bottom = Input(S.Element("ReserveRows").A("bottom", "0"));
        var wrap = Select(["Внутри ячейки", "В следующие строки"], S.Element("WrapMode")?.Value == "NextRow" ? 1 : 0);
        var reg = S.Child("RegistrationList");
        var add = Check("Лист регистрации изменений", reg.B("addToList", true));
        var n = Input(reg.A("startingFromPage", "1"));
        var extra = Check("Графа 30 над основной надписью", S.B("drawGraf30", true));
        var gap = Input(S.A("sectionGap", "1"));
        var notes = Input(S.A("notesGap", "3"));
        var clear = Check("Сбросить индивидуальные переносы, высоты, отступы и регистрацию", false);
        var box = Stack(Label("Общие параметры документов", 17),
            Label("Параметры листов отдельного документа имеют приоритет.", 13), clear,
            Field("Между разделами и категориями, строк", gap),
            Field("Перед примечаниями, строк", notes), extra, Field("Перенос", wrap), Field("Высота, мм (0 — авто)", h), Field("Резерв сверху", top), Field("Резерв снизу", bottom), add, Field("Минимум листов", n), new Separator(), Field("Системные шрифты", fonts), Row(system, italic), Field("Имя или путь", Row(path, choose)), Label("Пустое поле — GOST_A.TTF. Размеры указаны в мм."));
        var sizes = new Dictionary<string, TextBox>();
        foreach (var pair in new[]
        {
            ("TableText", "Текст"),
            ("TableHeader", "Заголовок таблицы"),
            ("SectionHeader", "Раздел"),
            ("TitleBlockText", "Наименование"),
            ("TitleBlockLarge", "Обозначение")
        }

        )
        {
            var t = Input(f.Element(pair.Item1)?.Value ?? (pair.Item1 == "TitleBlockLarge" ? "5" : "3.5"));
            sizes[pair.Item1] = t;
            box.Children.Add(Field(pair.Item2, t));
        }

        box.Children.Add(Button("Восстановить размеры", () =>
        {
            h.Text = "0";
            foreach (var (k, t) in sizes)
                t.Text = k == "TitleBlockLarge" ? "5" : "3.5";
        }));
        if (!await Dialog("Настройки проекта", box, "Сохранить", 735, 705))
            return;
        var x = new XElement(P);
        var s = x.Child("Settings");
        var font = s.Child("Font");
        font.SetAttributeValue("source", path.Text);
        font.SetAttributeValue("isSystemFont", system.IsChecked);
        font.SetAttributeValue("italic", italic.IsChecked);
        foreach (var (k, t) in sizes)
            font.SetElementValue(k, Mm(t, 1, 20));
        s.SetAttributeValue("sectionGap", Number(gap, 0, 99));
        s.SetAttributeValue("notesGap", Number(notes, 0, 99));
        if (clear.IsChecked == true)
        {
            string[] keys = ["height", "wrap", "register", "threshold", "firstTop", "firstBottom",
                "nextTop", "nextBottom", "sectionGap", "notesGap"];
            foreach (var doc in s.Child("Documents").Elements("Document"))
                foreach (string key in keys)
                    doc.Attribute(key)?.Remove();
        }
        s.SetAttributeValue("drawGraf30", extra.IsChecked);
        s.SetElementValue("RowHeight", Mm(h));
        s.SetElementValue("WrapMode", wrap.SelectedIndex == 1 ? "NextRow" : "MultiLineInCell");
        s.Child("ReserveRows").SetAttributeValue("top", Number(top));
        s.Child("ReserveRows").SetAttributeValue("bottom", Number(bottom));
        s.Child("RegistrationList").SetAttributeValue("addToList", add.IsChecked);
        s.Child("RegistrationList").SetAttributeValue("startingFromPage", Number(n, 1));
        for (int i = 0; i < Kinds.Length; i++)
        {
            using var l = new Layout(x, i, NameExtra);
            l.Grid(true);
            l.Grid(false);
        }

        w.Snapshot();
        S.ReplaceWith(new XElement(s));
        Refresh();
    }

    Control TemplateEditor(int index, XElement list)
    {
        var rows = Stack();
        var box = Stack(Label(index < 2 ? "Шаблон раздела «Документация»" : "Начальные строки ведомости", 17),
            Label("Для новых проектов и импорта. Код добавляется к номеру изделия или платы.", 13),
            Label("Изменения попадут в существующий проект только после подтверждения при повторном импорте.", 13),
            rows);
        void Draw()
        {
            rows.Children.Clear();
            var header = Row();
            var columns = new List<(string key, string title, int width)>();
            if (index < 2)
                columns.Add(("format", "Формат", 76));
            columns.Add(("code", "Код", 80));
            columns.Add(("name", "Наименование", 290));
            columns.Add(("note", "Примечание", 155));
            foreach (var column in columns)
            {
                var title = Label(column.title, 13);
                title.Width = column.width;
                header.Children.Add(title);
            }
            rows.Children.Add(header);
            foreach (var item in list.Elements("Item"))
            {
                var line = Row();
                foreach (var column in columns)
                {
                    var input = Input(item.A(column.key), column.width);
                    input.TextChanged += (_, _) => item.SetAttributeValue(column.key, input.Text.Trim());
                    line.Children.Add(input);
                }
                line.Children.Add(Button("↑", () =>
                {
                    var previous = item.ElementsBeforeSelf().LastOrDefault();
                    if (previous == null)
                        return;
                    item.Remove();
                    previous.AddBeforeSelf(item);
                    Draw();
                }));
                line.Children.Add(Button("↓", () =>
                {
                    var next = item.ElementsAfterSelf().FirstOrDefault();
                    if (next == null)
                        return;
                    item.Remove();
                    next.AddAfterSelf(item);
                    Draw();
                }));
                line.Children.Add(Button("Удалить", () =>
                {
                    item.Remove();
                    Draw();
                }));
                rows.Children.Add(line);
            }
        }
        Draw();
        box.Children.Add(Row(Button("+ Строка", () =>
        {
            list.Add(Templates.Item(index < 2 ? "А4" : "", "", ""));
            Draw();
        }), Button("Вернуть исходный шаблон", () =>
        {
            list.ReplaceNodes(Templates.List(null, index).Elements());
            Draw();
        })));
        return box;
    }

    double NameExtra => Math.Clamp(Num(Pref.A("nameExtra"), 0), 0, Layout.MaxTransfer);

    async Task Preferences()
    {
        var dark = Check("Тёмная тема", Pref.B("dark"));
        var interval = Input(Pref.A("interval", "2"));
        var use = Check("Использовать параметры текущего проекта для новых проектов", false);
        var extra = Input(NameExtra.ToString("0.##"));
        extra.Tag = "nameExtra";
        var dimensions = Label("", 13);
        void ExplainWidth()
        {
            var value = Num(extra.Text, -1);
            dimensions.Text = value < 0 || value > Layout.MaxTransfer
                ? $"Допустимо от 0 до {Layout.MaxTransfer} мм."
                : $"А4 • Обозначение {70 - value:0.##} мм   /   Наименование {63 + value:0.##} мм";
        }
        extra.TextChanged += (_, _) => ExplainWidth();
        ExplainWidth();
        var general = Stack(Label("Интерфейс и файлы", 17), dark, Field("Автосохранение, мин", interval),
            use, Label(w.PreferencesFile, 13), new Separator(), Label("Импорт САПР", 17),
            Async("Профили импорта", Profiles), new Separator(), Label("Обе спецификации • PDF", 17),
            Field("Передать от «Обозначения» к «Наименованию», мм", extra), dimensions,
            Label("0 — стандартные ширины. Изменение от 0 до 15 мм действует на просмотр и экспорт всех проектов.", 13));

        var catalog = MaterialCatalog.Read(Pref);
        var materials = Stack(CatalogEditor(catalog), new Separator(),
            Label("Если материал не подобран", 17),
            Label("Доступны {материал} и {толщина}. Толщина включает единицу измерения.", 13));
        var patterns = new Dictionary<string, TextBox>();
        foreach (var kind in Templates.Materials.Keys)
        {
            var input = Input(Templates.Pattern(Pref, kind), 390);
            materials.Children.Add(Field(Templates.MaterialType(kind), input));
            patterns[kind] = input;
        }
        materials.Children.Add(Button("Вернуть исходные названия", () =>
        {
            foreach (var (kind, input) in patterns)
                input.Text = Templates.Materials[kind];
        }));

        var components = Stack(Label("Наименование компонента при импорте", 17),
            Label("Поля шаблона — {группа}, {имя}, {документ}, {поставщик}.", 13),
            Label("В спецификации и ПЭ3 поставщик зависит от выбора при импорте. В ВП он всегда есть в отдельной графе.", 13));
        var captions = new Dictionary<string, TextBox>();
        foreach (var (key, pattern) in Templates.Captions)
        {
            var input = Input(Pref.Element("Captions").A(key, pattern), 460);
            captions[key] = input;
            components.Children.Add(Field(Names[Array.IndexOf(Kinds, key)], input));
        }
        components.Children.Add(Button("Вернуть исходные шаблоны", () =>
        {
            foreach (var (key, input) in captions)
                input.Text = Templates.Captions[key];
        }));

        var lists = new Dictionary<int, XElement>();
        var pages = new List<TabItem> { new() { Content = general } };
        foreach (int i in new[] { 0, 1, 4, 5 })
        {
            lists[i] = Templates.List(Pref, i);
            pages.Add(new TabItem { Content = TemplateEditor(i, lists[i]) });
        }
        pages.Add(new TabItem { Content = materials });
        pages.Add(new TabItem { Content = components });
        string[] titles = ["Общие", "Спецификация", "Спец. ПП", "ВН", "ВН ПП", "Материалы", "Компоненты"];
        for (int i = 0; i < pages.Count; i++)
        {
            pages[i].Header = Label(titles[i], 15);
            pages[i].Padding = new Thickness(9, 8);
        }
        var tabs = new TabControl { ItemsSource = pages, Width = 805, SelectedIndex = 0 };
        bool ValidWidth()
        {
            if (Num(extra.Text, -1) is >= 0 and <= Layout.MaxTransfer)
                return true;
            tabs.SelectedIndex = 0;
            extra.Focus();
            return false;
        }
        if (await Dialog("Настройки программы", tabs, "Сохранить", 885, 660, validate: ValidWidth))
        {
            int minutes = Number(interval, 1, 1440);
            foreach (var list in lists.Values)
            {
                var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var row in list.Elements())
                {
                    if (string.IsNullOrWhiteSpace(row.A("name")))
                        throw new FormatException("Укажите название строки шаблона.");
                    if (row.A("code") != "" && !codes.Add(row.A("code")))
                        throw new FormatException("Код повторяется в шаблоне: " + row.A("code"));
                }
            }
            foreach (var (key, input) in captions)
                Pref.Child("Captions").SetAttributeValue(key, string.IsNullOrWhiteSpace(input.Text) ? null : input.Text.Trim());
            Pref.Child("Templates").ReplaceNodes(lists.Values);
            Pref.Child("MaterialCatalog").ReplaceWith(MaterialCatalog.Export(catalog));
            foreach (var (kind, input) in patterns)
                Pref.Child("Materials").SetAttributeValue(kind, input.Text.Trim());
            Pref.SetAttributeValue("nameExtra", Mm(extra, 0, Layout.MaxTransfer));
            Pref.SetAttributeValue("interval", minutes);
            Pref.SetAttributeValue("dark", dark.IsChecked);
            if (use.IsChecked == true)
            {
                Pref.Element("Settings")?.Remove();
                Pref.Add(new XElement(S));
            }

            w.SavePrefs();
            ApplyTheme();
            Refresh();
        }
    }
}

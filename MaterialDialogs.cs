partial class Editor
{
    Control CatalogEditor(List<MaterialEntry> entries)
    {
        var rows = Stack();
        var search = Input("", 365);
        search.Watermark = "Тип, толщина, марка, ГОСТ или ТУ";
        async Task Edit(MaterialEntry old)
        {
            var kinds = Templates.Materials.Keys.ToArray();
            var kind = Select(kinds.Select(Templates.MaterialType).ToArray(), Array.IndexOf(kinds, old?.Kind));
            var clad = Select(["Не указано", "Двустороннее", "Без фольги", "Одностороннее"], old?.CopperSides switch
            {
                2 => 1,
                0 => 2,
                1 => 3,
                _ => 0
            });
            var cladding = Field("Фольгирование", clad);
            cladding.IsVisible = kind.SelectedIndex == 0;
            kind.SelectionChanged += (_, _) => cladding.IsVisible = kind.SelectedIndex == 0;
            var size = Input(old?.Size ?? "", 320);
            size.Watermark = "0,8 мм или 35 мкм";
            var name = Input(old?.Name ?? "", 320);
            var standard = Input(old?.Standard ?? "", 320);
            size.Tag = "thickness";
            name.Tag = "materialName";
            standard.Tag = "standard";
            var box = Stack(Field("Тип материала", kind), cladding, Field("Толщина", size),
                Field("Полное наименование", name), Field("ГОСТ или ТУ", standard),
                Label("Без единицы измерения толщина вводится в мм. В спецификации после наименования будет указан ГОСТ или ТУ.", 13));
            box.MaxWidth = 560;
            var message = Label("");
            message.Foreground = Danger;
            box.Children.Add(message);
            var id = old?.Id ?? Guid.NewGuid().ToString("N");
            MaterialEntry item = null;
            bool Validate()
            {
                var mm = MaterialCatalog.Millimeters(size.Text);
                item = new MaterialEntry(id, kinds[kind.SelectedIndex], mm, name.Text.Trim(), standard.Text.Trim());
                if (item.Kind == "Ядро" && clad.SelectedIndex != 0)
                    item = item with
                    {
                        CopperSides = clad.SelectedIndex switch
                        {
                            1 => 2,
                            2 => 0,
                            _ => 1
                        }
                    };
                if (mm <= 0 || item.Name == "")
                    message.Text = "Укажите положительную толщину и наименование.";
                else if (entries.Any(e => e.Id != id && e.Kind == item.Kind && e.Mm == mm &&
                    e.Caption.Equals(item.Caption, StringComparison.OrdinalIgnoreCase)))
                    message.Text = "Такая запись уже есть в справочнике.";
                else
                    return true;
                return false;
            }
            if (!await Dialog("Карточка материала", box, "Применить", 650, 490, validate: Validate))
                return;
            if (old == null)
                entries.Add(item);
            else
                entries[entries.IndexOf(old)] = item;
            search.Text = "";
            Draw();
        }

        void Draw()
        {
            rows.Children.Clear();
            foreach (var item in entries.OrderBy(e => e.Kind).ThenBy(e => e.Mm))
            {
                if (!item.ToString().Replace(',', '.').Contains(search.Text.Trim().Replace(',', '.'), StringComparison.OrdinalIgnoreCase))
                    continue;
                var text = Label(item.ToString());
                text.Width = 530;
                rows.Children.Add(Row(text, Async("Изменить", () => Edit(item)), Button("Удалить", () =>
                {
                    entries.Remove(item);
                    Draw();
                })));
            }
            if (rows.Children.Count == 0)
                rows.Children.Add(Label(entries.Count == 0 ? "Добавьте материал для автоматического подбора при импорте." : "Совпадений нет.", 13));
        }
        var status = Label("Изменения вступят в силу после сохранения настроек программы.", 13);
        async Task LoadCatalog(bool builtIn)
        {
            var file = builtIn ? MaterialCatalog.DefaultPath : await Pick("Справочник материалов", "*.xml");
            if (file == null)
                return;
            var incoming = MaterialCatalog.ImportFile(file);
            var merged = new List<MaterialEntry>(entries);
            int added = MaterialCatalog.Merge(merged, incoming);
            var mode = Select(["Добавить без перезаписи", "Заменить весь справочник"], 0);
            var summary = Stack(Label($"В справочнике {entries.Count}, в файле {incoming.Count}."),
                Label($"При добавлении новых записей — {added}. Совпадений по идентификатору или материалу — {incoming.Count - added}."),
                mode, Label("При замене останутся только записи из выбранного файла.", 13));
            if (!await Dialog("Импорт справочника", summary, "Применить", 660, 350))
                return;
            entries.Clear();
            entries.AddRange(mode.SelectedIndex == 1 ? incoming : merged);
            search.Text = "";
            Draw();
            status.Text = $"Записей после импорта — {entries.Count}. Сохраните настройки программы.";
        }

        async Task SaveCatalog()
        {
            var file = await Destination("Справочник материалов.xml", "xml");
            if (file == null)
                return;
            if (!file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                file += ".xml";
                if (File.Exists(file) && !await Ask($"Заменить {file}?", "Заменить"))
                    return;
            }
            foreach (var reserved in new[] { MaterialCatalog.DefaultPath, Path.Combine(DataDir, "defaults.xml"), w.PreferencesFile })
                if (Path.GetFullPath(file).Equals(Path.GetFullPath(reserved), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Для экспорта выберите другое имя файла.");
            Save(MaterialCatalog.Export(entries), file, backup: true);
            status.Text = $"Экспортировано записей — {entries.Count}.";
        }
        search.TextChanged += (_, _) => Draw();
        Draw();
        return Stack(Label("Справочник материалов платы", 17),
            Row(Async("+ Материал", () => Edit(null), true), Async("Импорт XML", () => LoadCatalog(false)),
                Async("Экспорт XML", SaveCatalog), Async("Из поставки", () => LoadCatalog(true))),
            status, search,
            Label("Для автоподбора должны совпасть тип и толщина. При нескольких совпадениях выберите запись вручную.", 13),
            new ScrollViewer { Content = rows, MaxHeight = 208 });
    }

    async Task<bool> ChooseCladding(Import.Source source, XElement options, XElement saved)
    {
        var cores = MaterialCatalog.Layers(source.Variables).Where(l => l.Kind == "Ядро").ToList();
        bool missing = MaterialCatalog.MissingStack(source.Variables);
        if (missing)
            cores.Add(MaterialCatalog.UnspecifiedCore);
        if (cores.Count == 0)
            return true;

        var box = Stack(Label("Фольгирование стеклотекстолита", 17),
            Label("Верх — к лицевой стороне платы (Top), низ — к обратной (Bottom). Фольга на выбранной стороне уже входит в материал.", 14));
        box.MaxWidth = 625;
        var choices = new List<(BoardLayer core, ComboBox pick)>();
        foreach (var core in cores)
        {
            var previous = core.SavedCladding(saved);
            var items = new List<string>
            {
                "Выберите вариант",
                "Двустороннее — фольга с обеих сторон",
                "Без фольги — учитывать медь отдельно",
                "Одностороннее — фольга сверху (Top)",
                "Одностороннее — фольга снизу (Bottom)"
            };
            string title = $"Слой {core.Key[5..]}   {core.Material}   {core.Thickness}";
            if (missing)
            {
                title = "В САПР нет описания слоёв. Можно задать один лист стеклотекстолита вручную.";
                items.Add("Не добавлять материалы автоматически");
            }
            var pick = Select(items.ToArray(), (int?)previous ?? 0);
            pick.Width = 580;
            box.Children.Add(Stack(new Separator(), Label(title), pick));
            choices.Add((core, pick));
        }

        var error = Label("");
        error.Foreground = Danger;
        box.Children.Add(error);
        bool Validate()
        {
            foreach (var (core, pick) in choices)
            {
                if (pick.SelectedIndex <= 0)
                {
                    error.Text = $"Выберите вариант для слоя {core.Key[5..]}.";
                    pick.BringIntoView();
                    pick.Focus();
                    return false;
                }
            }
            options.Elements("Core").Remove();
            foreach (var (core, pick) in choices)
                if (pick.SelectedIndex <= (int)Cladding.Bottom)
                    core.SetCladding(options, (Cladding)pick.SelectedIndex);
            return true;
        }

        return await Dialog("Импорт • фольгирование", box, "Далее", 705, Math.Min(650, 285 + 95 * cores.Count), validate: Validate);
    }

    async Task<bool> ChooseMaterials(Import.Source source, XElement prefs, XElement options)
    {
        var catalog = MaterialCatalog.Read(prefs);
        var saved = P.Element("ImportOptions");
        if (saved.A("project") != options.A("project"))
            saved = null;

        if (!await ChooseCladding(source, options, saved))
            return false;
        if (catalog.Count == 0)
            return true;

        var box = Stack(Label("Проверьте подбор по типу и толщине. Можно выбрать другую толщину того же типа вручную.", 14));
        var selections = new List<Action>();
        foreach (var layer in MaterialCatalog.BillLayers(source.Variables, options))
        {
            var matches = layer.Candidates(catalog);
            var candidates = catalog.Where(layer.Compatible)
                .OrderBy(e => Math.Abs(e.Mm - layer.Mm)).ToList();
            var fallback = Templates.Material(prefs, layer.Kind, layer.Material, layer.Thickness, layer.Clad);
            string auto = matches.Count == 1 ? "Авто · " + matches[0].Caption : "";
            var labels = new List<string> { auto, "По шаблону · " + fallback };
            foreach (var item in candidates)
                labels.Add($"{item.Size} · {item.Caption}");
            var previous = layer.Selection(saved);
            if (layer.Kind == "Ядро" && layer.Clad != layer.SavedCladding(saved))
                previous = "";
            int selected = previous switch
            {
                "" => 0,
                "template" => 1,
                _ => candidates.FindIndex(e => e.Id == previous) + 2
            };
            bool missing = selected == 1 && previous != "template";
            if (auto == "")
                labels[0] = matches.Count > 1 ? "Несколько совпадений — выберите материал" : "Нет точного совпадения — по шаблону";
            if (missing)
                labels[1] = "Запись удалена · по шаблону · " + fallback;
            var pick = Select(labels.ToArray(), selected);
            pick.Width = 735;
            var hint = Label("", 13);
            hint.MaxWidth = 720;
            void Explain()
            {
                int index = pick.SelectedIndex;
                if (index < 0)
                    return;
                hint.Text = "";
                if (index == 0 && matches.Count > 1)
                    hint.Text = $"Совпадений: {matches.Count}. Выберите запись или оставьте шаблон.";
                if (index >= 2 && candidates[index - 2].Mm != layer.Mm)
                    hint.Text = "Толщина выбрана вручную · " + labels[index];
                else if (index == 0 && matches.Count == 0)
                    hint.Text = "В спецификации · " + fallback;
                hint.IsVisible = hint.Text != "";
            }
            pick.SelectionChanged += (_, _) => Explain();
            Explain();
            string title = $"{layer.Key[5..]}. {Templates.MaterialType(layer.Kind)}   {layer.Material}   {layer.Thickness}";
            if (layer.Key == "layer0")
                title = "Стеклотекстолит • толщина не задана в САПР, выберите материал";
            if (layer.Key.StartsWith("foil-"))
                title = "Фольга • толщина не задана в САПР, выберите материал";
            box.Children.Add(Stack(new Separator(), Label(title, 16), pick, hint));
            selections.Add(() =>
            {
                int index = pick.SelectedIndex;
                if (index == 0 && matches.Count > 1)
                {
                    pick.BringIntoView();
                    pick.Focus();
                    hint.Foreground = Danger;
                    throw new FormatException("Выберите материал или шаблон для слоя " + layer.Key[5..]);
                }
                if (index > 0)
                    layer.Remember(options, index == 1 ? "template" : candidates[index - 2].Id);
            });
        }
        if (selections.Count == 0)
            box.Children.Add(Label("В проекте нет описания слоёв. Добавьте материалы вручную.", 15));
        var extra = Stack();
        var additions = new List<ComboBox>();
        void AddExtra(int index)
        {
            var list = Select(catalog.Select(item => item.ToString()).ToArray(), index);
            list.Width = 610;
            var line = Row(list);
            line.Children.Add(Button("Убрать", () =>
            {
                additions.Remove(list);
                extra.Children.Remove(line);
            }));
            extra.Children.Add(line);
            additions.Add(list);
        }
        foreach (var item in saved?.Elements("AdditionalMaterial") ?? [])
        {
            int index = catalog.FindIndex(e => e.Id == item.A("id"));
            if (index >= 0)
                AddExtra(index);
            else
                box.Children.Add(Label("Дополнительный материал отсутствует в справочнике. Выберите замену.", 13));
        }
        box.Children.Add(Stack(new Separator(), extra, Button("+ Материал из справочника", () => AddExtra(0))));
        var error = Label("");
        error.Foreground = Danger;
        box.Children.Add(error);
        bool Validate()
        {
            options.Elements("Layer").Remove();
            try
            {
                foreach (var collect in selections)
                    collect();
            }
            catch (FormatException e)
            {
                error.Text = e.Message;
                return false;
            }
            foreach (var list in additions)
                options.Add(new XElement("AdditionalMaterial", new XAttribute("id", catalog[list.SelectedIndex].Id)));
            return true;
        }
        return await Dialog("Импорт • материалы платы", box, "Далее", 835, 680, validate: Validate);
    }
}

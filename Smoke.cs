partial class Editor
{
    static void Capture(Window dlg, string path)
    {
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)dlg.Bounds.Width, (int)dlg.Bounds.Height));
        bitmap.Render(dlg);
        bitmap.Save(path);
    }

    public async Task Smoke(string file)
    {
        // Проверка настроек и размеров страниц не должна менять настройки пользователя.
        w.PreferencesFile = Path.Combine(Path.GetTempPath(), $"DocGOST2-smoke-{Guid.NewGuid():N}.xml");
        try
        {
            await RunSmoke(file);
        }
        finally
        {
            File.Delete(w.PreferencesFile);
            File.Delete(w.PreferencesFile + ".bak");
        }
    }

    static void Press(Window window, string label)
    {
        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == label);
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
    }

    async Task SmokeCatalog(string path)
    {
        var catalog = Pref.Child("MaterialCatalog");
        catalog.RemoveNodes();
        catalog.Add(new MaterialEntry("foil", "Фольга", 0.035m, "Фольга медная 35 мкм", "ТУ (пример)").Xml());
        catalog.Add(new MaterialEntry("prepreg", "Препрег", 0.2m, "Препрег 1080", "ТУ (пример)").Xml());
        var task = Preferences();
        await Task.Delay(350);
        var dialog = OwnedWindows.Single();
        dialog.GetVisualDescendants().OfType<TabControl>().Single().SelectedIndex = 5;
        await Task.Delay(200);
        Press(dialog, "+ Материал");
        await Task.Delay(300);
        var card = dialog.OwnedWindows.Single();
        var edits = card.GetVisualDescendants().OfType<TextBox>().Where(t => t.Tag is string).ToDictionary(t => (string)t.Tag);
        edits["thickness"].Text = "0,8";
        edits["materialName"].Text = "Стеклотекстолит FR4 0,8 мм";
        edits["standard"].Text = "ТУ (пример)";
        await Task.Delay(150);
        Capture(card, "material-card.png");
        Press(card, "Применить");
        await Task.Delay(350);
        Capture(dialog, "catalog.png");
        Press(dialog, "Сохранить");
        await task;
        var prefs = XElement.Load(w.PreferencesFile);
        var entries = MaterialCatalog.Read(prefs);
        if (entries.Count != 3 || !entries.Any(e => e.Mm == 0.8m))
            throw new Exception("Catalog persistence");

        var source = Import.Scan(path);
        var options = new XElement("ImportOptions", new XAttribute("project", Path.GetFileName(path)));
        var selection = ChooseMaterials(source, prefs, options);
        await Task.Delay(350);
        var question = OwnedWindows.Single();
        question.GetVisualDescendants().OfType<ComboBox>().Single().SelectedIndex = (int)Cladding.Bottom;
        await Task.Delay(150);
        Capture(question, "cladding.png");
        Press(question, "Далее");
        await Task.Delay(350);
        var picker = OwnedWindows.Single();
        var choices = picker.GetVisualDescendants().OfType<ComboBox>().ToList();
        Capture(picker, "material-import.png");
        choices[1].SelectedIndex = 2;
        await Task.Delay(100);
        Press(picker, "Далее");
        if (!await selection || options.Element("Layer") == null)
            throw new Exception("Manual catalog choice");
        var project = Import.Build(source, new XElement("Profile"), prefs, null, options).First();
        if (!project.Doc(1).Elements("Row").Any(r => r.A("name") == "Стеклотекстолит FR4 0,8 мм ТУ (пример)"))
            throw new Exception("Material name in board specification");
        P.Child("ImportOptions").ReplaceWith(new XElement(options));
        var repeat = ChooseMaterials(source, prefs, new XElement("ImportOptions", options.Attributes()));
        await Task.Delay(300);
        var repeatedQuestion = OwnedWindows.Single();
        if (repeatedQuestion.GetVisualDescendants().OfType<ComboBox>().Single().SelectedIndex != (int)Cladding.Bottom)
            throw new Exception("Cladding choice not restored");
        Press(repeatedQuestion, "Далее");
        await Task.Delay(350);
        var again = OwnedWindows.Single();
        if (again.GetVisualDescendants().OfType<ComboBox>().ElementAt(1).SelectedIndex != 2)
            throw new Exception("Manual catalog choice not restored");
        again.Close(false);
        await repeat;
        w.Saved = P.ToString(SaveOptions.DisableFormatting);
    }

    async Task RunSmoke(string file)
    {
        if (file.StartsWith("catalog:"))
        {
            await SmokeCatalog(file[8..]);
            return;
        }
        if (file == "width")
        {
            var task = Preferences();
            await Task.Delay(350);
            var dialog = OwnedWindows.Single();
            var width = dialog.GetVisualDescendants().OfType<TextBox>().Single(t => t.Tag as string == "nameExtra");
            width.Text = "8,5";
            await Task.Delay(180);
            Capture(dialog, "width.png");
            Press(dialog, "Сохранить");
            await task;
            if (NameExtra != 8.5 || Num(XElement.Load(w.PreferencesFile).A("nameExtra"), 0) != 8.5)
                throw new Exception("Width preference");
            index = 1;
            D.Add(new XElement("Row", new XAttribute("section", 7),
                new XAttribute("name", "Стеклотекстолит фольгированный\nLAMPLEX 135 FR-4, 1,2 мм\nТУ 22.21.42-001-25145521-2021")));
            var preview = Preview();
            await Task.Delay(350);
            var warning = OwnedWindows.Single();
            if (warning.Title != "Мелкий текст в спецификации")
                throw new Exception("Missing width warning");
            Capture(warning, "warning.png");
            warning.Close(false);
            await preview;
            w.Saved = P.ToString(SaveOptions.DisableFormatting);
            return;
        }
        if (file == "settings")
        {
            var task = Preferences();
            await Task.Delay(450);
            var dialog = OwnedWindows.Single();
            var tabs = dialog.GetVisualDescendants().OfType<TabControl>().Single();
            for (int i = 0; i < tabs.ItemCount; i++)
            {
                tabs.SelectedIndex = i;
                await Task.Delay(150);
                Capture(dialog, $"settings-{i}.png");
            }
            dialog.Close(true);
            await task;
            var project = ProjectSettings();
            await Task.Delay(300);
            var window = OwnedWindows.Single();
            Capture(window, "project.png");
            window.Close(false);
            await project;
            return;
        }
        if (file == "about")
        {
            foreach (var dark in new[] { false, true })
            {
                Pref.SetAttributeValue("dark", dark);
                ApplyTheme();
                var task = About();
                await Task.Delay(350);
                var dlg = OwnedWindows.Single();
                if (!dlg.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == "Версия " + ProductVersion))
                    throw new Exception("Missing version");
                if (!dlg.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == Author))
                    throw new Exception("Missing author");
                Capture(dlg, dark ? "about-dark.png" : "about-light.png");
                dlg.Close();
                await task;
            }
            return;
        }
        if (file.EndsWith(".kicad_pro"))
        {
            var source = Import.Scan(file);
            var profile = Pref.Find("Profile", "name", "KiCad");
            foreach (bool second in new[] { false, true })
            {
                var choice = ChooseBom(source, profile);
                await Task.Delay(400);
                var dlg = OwnedWindows.Single();
                var controls = dlg.GetVisualDescendants().OfType<ComboBox>().ToList();
                if (controls.Count != 5)
                    throw new Exception("Five BOM controls expected");
                string[] expected = ["Reference", "NAME", "DOC", "COMMENT"];
                for (int k = 0; k < 4; k++)
                {
                    if (!second)
                        controls[k].SelectedItem = expected[k];
                    if (controls[k].SelectedItem?.ToString() != expected[k])
                        throw new Exception("BOM selection " + k);
                }
                if (!second)
                {
                    using var bmp = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)dlg.Bounds.Width, (int)dlg.Bounds.Height));
                    bmp.Render(dlg);
                    bmp.Save("bom.png");
                }
                dlg.Close(true);
                var mapping = await choice;
                var optionsTask = ChooseImportOptions(source, profile);
                await Task.Delay(350);
                var optionsDlg = OwnedWindows.Single();
                var numbers = optionsDlg.GetVisualDescendants().OfType<TextBox>().Where(t => t.Tag is "number" or "pcb").ToList();
                var supplier = optionsDlg.GetVisualDescendants().OfType<CheckBox>().Single();
                if (!second)
                {
                    numbers[0].Text = "АБВГ.123456.000";
                    numbers[1].Text = "АБВГ.123456.001";
                    supplier.IsChecked = true;
                }
                else if (numbers[0].Text != "АБВГ.123456.000" || numbers[1].Text != "АБВГ.123456.001" || supplier.IsChecked != true)
                    throw new Exception("Options not restored");
                await Task.Delay(100);
                Capture(optionsDlg, "numbers.png");
                optionsDlg.Close(true);
                var options = await optionsTask;
                w.Reset(Import.Build(source, profile, Pref, mapping, options).First(), "");
                Refresh();
                if (P.Config(1).B("exportEnabled", true))
                    throw new Exception("Board enabled");
                var settingsTask = PageSettings();
                await Task.Delay(350);
                var pageDlg = OwnedWindows.Single();
                Capture(pageDlg, "pages.png");
                pageDlg.Close(false);
                await settingsTask;
            }
            return;
        }
        var openingTask = OpenPath(file);
        for (int t = 0; t < 100 && !openingTask.IsCompleted; t++)
        {
            await Task.Delay(50);
            var prompt = OwnedWindows.FirstOrDefault();
            if (prompt != null)
            {
                prompt.Close(true);
                break;
            }
        }

        await openingTask.WaitAsync(TimeSpan.FromSeconds(10));
        if (!IsEffectivelyEnabled || OwnedWindows.Any() || D.Elements("Row").Count() == 0)
            throw new Exception("Editor blocked after open");
        var firstCell = table.Children.OfType<StackPanel>().SelectMany(panel => panel.Children).OfType<TextBox>().First();
        firstCell.Focus();
        firstCell.Text = "Проверка";
        await Task.Delay(50);
        if (D.Elements("Row").First().A("format") != "Проверка")
            throw new Exception("Edit failed " + D.Elements("Row").First() + " " + firstCell.Text);
        History(true);
        if (D.Elements("Row").Count() > BatchSize)
        {
            Page(1);
            await Task.Delay(50);
            if (offset != BatchSize)
                throw new Exception("Pagination failed");
            Page(-1);
        }

        await Task.Delay(350);
        using var target = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height));
        target.Render(this);
        target.Save("smoke.png");
        foreach (bool dark in new[] { true, false })
        {
            Pref.SetAttributeValue("dark", dark);
            ApplyTheme();
            await Task.Delay(250);
            var label = dark ? "dark" : "light";
            Capture(this, label + ".png");
            var pageTask = PageSettings();
            await Task.Delay(250);
            var settingsWindow = OwnedWindows.Single();
            Capture(settingsWindow, label + "-dialog.png");
            settingsWindow.Close(false);
            await pageTask;
        }
        for (int j = 0; j < 105; j++)
            D.Add(new XElement("Row"));
        Refresh();
        foreach (var size in PageSizes)
        {
            var selector = pager.GetVisualDescendants().OfType<ComboBox>().Single();
            selector.SelectedIndex = Array.IndexOf(PageSizes, size);
            await Task.Delay(100);
            Page(1);
            if (BatchSize != size || offset != size)
                throw new Exception("Pagination " + size);
            Page(-1);
        }
        for (index = 0; index < Kinds.Length; index++)
        {
            Refresh();
            int n = D.Elements("Row").Count();
            Insert(false);
            History(true);
            if (D.Elements("Row").Count() != n)
                throw new Exception("Undo failed");
        }

        index = 0;
        Refresh();
        w.Saved = P.ToString(SaveOptions.DisableFormatting);
    }
}

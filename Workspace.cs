class Workspace
{
    public XElement Project = New(), Preferences;
    public string FileName = "", Saved = "", PreferencesFile;
    public bool Dirty => Saved != Project.ToString(SaveOptions.DisableFormatting);
    public string Recovery
    {
        get; private set;
    }
    readonly string applicationDir;
    readonly string recoveryDir;
    string preferredCopy;
    string fallbackCopy;

    static string CopyName(string path)
    {
        if (string.IsNullOrEmpty(path))
            return "untitled.autosave";

        // Одноимённые проекты из разных каталогов не должны перезаписывать друг друга.
        var fullPath = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows())
            fullPath = fullPath.ToUpperInvariant();
        var bytes = System.Text.Encoding.UTF8.GetBytes(fullPath);
        var hash = System.Security.Cryptography.SHA256.HashData(bytes);
        var id = Convert.ToHexString(hash, 0, 8);
        var name = Path.GetFileName(path);
        if (name.Length > 48)
            name = Path.GetExtension(path).TrimStart('.');
        return $"{name}.{id}.autosave";
    }

    void LocateRecovery()
    {
        var name = CopyName(FileName);
        preferredCopy = Path.Combine(applicationDir, name);
        fallbackCopy = Path.Combine(recoveryDir, name);
        var candidates = new List<string> { preferredCopy, fallbackCopy };
        if (FileName != "")
            candidates.Add(FileName + ".autosave");

        Recovery = candidates.Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault() ?? preferredCopy;
    }

    void SaveCopy(string target)
    {
        bool ownFile = target == Recovery && ownedCopy != "" && ownedCopy == CopyId();
        Save(Project, target, backup: !ownFile);
        Recovery = target;
    }

    public static string ProfileDir => Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DocGOST")).FullName;

    string ownedCopy = "";
    string lastAutosaved;
    public string PendingCopy
    {
        get; private set;
    }

    string CopyId()
    {
        var file = new FileInfo(Recovery);
        return file.Exists ? file.LastWriteTimeUtc.Ticks + "-" + file.Length : "";
    }

    public bool CanRestore()
    {
        var id = CopyId();
        if (id == "" || (File.Exists(FileName) && File.GetLastWriteTimeUtc(Recovery) <= File.GetLastWriteTimeUtc(FileName)))
            return false;
        if (Preferences.Elements("HiddenCopy").Any(x => x.A("path") == Recovery && x.A("id") == id))
            return false;
        if (XNode.DeepEquals(Project, Read(Recovery)))
            return false;
        PendingCopy = id;
        return true;
    }

    public void HideCopy()
    {
        if (PendingCopy != null && PendingCopy == CopyId())
        {
            Preferences.Find("HiddenCopy", "path", Recovery).SetAttributeValue("id", PendingCopy);
            SavePrefs();
        }
        PendingCopy = null;
    }

    public void Restore()
    {
        if (PendingCopy == null || PendingCopy != CopyId())
            throw new IOException("Автокопия изменилась. Откройте её вручную.");
        var copy = Read(Recovery);
        Snapshot();
        Project = copy;
        ownedCopy = PendingCopy;
        PendingCopy = null;
        lastAutosaved = Project.ToString(SaveOptions.DisableFormatting);
    }

    public bool Autosave()
    {
        var state = Project.ToString(SaveOptions.DisableFormatting);
        if (state == Saved || state == lastAutosaved)
            return false;
        // Keep a previous session's recovery file until this session has its own.
        try
        {
            SaveCopy(preferredCopy);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            SaveCopy(fallbackCopy);
        }
        ownedCopy = CopyId();
        PendingCopy = null;
        lastAutosaved = state;
        return true;
    }

    public void FinishSession()
    {
        if (ownedCopy != "" && ownedCopy == CopyId())
        {
            PendingCopy = ownedCopy;
            HideCopy();
        }
        ownedCopy = "";
        PendingCopy = null;
        lastAutosaved = null;
    }

    public string InitWarning = "";
    public Workspace() : this(AppContext.BaseDirectory, ProfileDir) { }

    internal Workspace(string applicationDir, string recoveryDir)
    {
        this.applicationDir = applicationDir;
        this.recoveryDir = recoveryDir;
        var dir = AppContext.BaseDirectory;
        PreferencesFile = Path.Combine(dir, "settings.xml");
        var fallback = Path.Combine(ProfileDir, "settings.xml");
        if (!File.Exists(PreferencesFile) && File.Exists(fallback))
            PreferencesFile = fallback;
        Preferences = XElement.Load(Path.Combine(DataDir, "defaults.xml"));
        try
        {
            if (File.Exists(PreferencesFile))
                Preferences = XElement.Load(PreferencesFile);
            else if (File.Exists(Path.Combine(dir, "settings.sGOST")))
            {
                Preferences.Elements("Option").Remove();
                Preferences.Add(Legacy(Path.Combine(dir, "settings.sGOST")).Elements());
                SavePrefs();
            }
        }
        catch (Exception e)
        {
            InitWarning = e.Message;
        }

        try
        {
            MaterialCatalog.Initialize(Preferences);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            InitWarning += " Не удалось загрузить справочник материалов. " + e.Message;
        }

        if (!Preferences.Elements("Profile").Any())
        {
            foreach (var suffix in new[]
            {
                "",
                "KiCad"
            }

            )
            {
                var profile = Preferences.Find("Profile", "name", suffix == "" ? "Altium" : "KiCad");
                foreach (var (k, oldName) in new[]
                {
                    ("reference", "designator"),
                    ("componentName", "name"),
                    ("document", "docum"),
                    ("note", "note"),
                    ("number", "prjDocNumber"),
                    ("pcb", "pcbDocNumber"),
                    ("title", "prjNameStr1"),
                    ("pcbName", "pcbNameStr1")
                }

                )
                {
                    var option = Preferences.Elements("Option").FirstOrDefault(e => e.A("key") == oldName + "PropName" + suffix).A("value");
                    if (option != "")
                        profile.SetAttributeValue(k, string.Join(",", (option + "," + Import.Defaults[k]).Split(',').Distinct()));
                }
            }
        }

        Reset(Blank(), "");
    }

    public XElement Blank()
    {
        var p = New();
        Templates.Fill(p, Preferences, "", "");
        p.Child("Settings").SetAttributeValue("drawGraf30", Preferences.Elements("Option").FirstOrDefault(e => e.A("key") == "drawGraf30").B("value", true));
        if (Preferences.Element("Settings") is { } s)
            p.Element("Settings").ReplaceWith(new XElement(s));
        EnsureBoardList(p);
        return p;
    }

    public void SavePrefs()
    {
        try
        {
            Save(Preferences, PreferencesFile, true);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            PreferencesFile = Path.Combine(ProfileDir, "settings.xml");
            Save(Preferences, PreferencesFile, true);
        }
    }

    readonly List<XElement> undo = new(), redo = new();
    public void Reset(XElement x, string path)
    {
        FinishSession();
        Project = x;
        FileName = path;
        LocateRecovery();
        Saved = x.ToString(SaveOptions.DisableFormatting);
        undo.Clear();
        redo.Clear();
    }

    public void Snapshot()
    {
        undo.Add(new XElement(Project));
        // Bound memory when opening large boards with thousands of components.
        int limit = Math.Clamp(100000 / Math.Max(1, Project.Descendants("Row").Count()), 3, 100);
        while (undo.Count > limit)
            undo.RemoveAt(0);
        redo.Clear();
    }

    public void Move(bool back)
    {
        var (src, dst) = back ? (undo, redo) : (redo, undo);
        if (src.Count == 0)
            return;
        dst.Add(Project);
        Project = src.Last();
        src.RemoveAt(src.Count - 1);
    }

    public void Write(string path)
    {
        path = ProjectPath(path);
        var old = Recovery;
        Save(Project, path, true);
        if (ownedCopy != "" && ownedCopy == CopyId() && !string.Equals(old, path, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                File.Delete(old);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException)
            {
                // Проект уже сохранён. Автокопия из защищённой папки останется на диске.
            }
        }
        ownedCopy = "";
        lastAutosaved = null;
        PendingCopy = null;
        FileName = path;
        LocateRecovery();
        Saved = Project.ToString(SaveOptions.DisableFormatting);
    }

    public void Switch(XElement variant)
    {
        var v = Project.Child("Variants");
        variant.Remove();
        v.Remove();
        v.Add(Project);
        Project = variant;
        Project.Add(v);
    }

    public void AddVariants(List<XElement> projects)
    {
        var p = projects.First();
        foreach (var variant in projects.Skip(1))
            p.Child("Variants").Add(variant);
        Reset(p, "");
        Saved = "";
    }
}

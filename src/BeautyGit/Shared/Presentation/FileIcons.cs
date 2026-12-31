namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly Dictionary<string, string> ResolvedFileIcons = new(StringComparer.OrdinalIgnoreCase);

    static SvgDocument ColoredIcon(string body) => SvgDocument.Parse($"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="none">{body}</svg>""");

    static SvgDocument StrokeIcon(string color, string paths, double width = 1.9) =>
        ColoredIcon($"""<g stroke="{color}" stroke-width="{width}" stroke-linecap="round" stroke-linejoin="round">{paths}</g>""");

    static readonly Dictionary<string, SvgDocument> CustomFileIcons = new(StringComparer.Ordinal)
    {
        ["git"] = ColoredIcon(
            """
            <rect x="4.2" y="4.2" width="15.6" height="15.6" rx="2.6" transform="rotate(45 12 12)" fill="#F05032"/>
            <g stroke="#FFFFFF" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round">
              <path d="M9.6 7.4v9.2M9.6 9.6l4.6 4.6"/>
              <circle cx="9.6" cy="9.2" r="1.4" fill="#FFFFFF" stroke="none"/>
              <circle cx="9.6" cy="16.4" r="1.4" fill="#FFFFFF" stroke="none"/>
              <circle cx="14.4" cy="14.4" r="1.4" fill="#FFFFFF" stroke="none"/>
            </g>
            """
        ),
        ["json"] = StrokeIcon(
            "#D98A16",
            """<path d="M8.5 4.5C6.5 4.5 6 5.5 6 7v2.8c0 1.2-.8 2-2 2.2 1.2.2 2 1 2 2.2V17c0 1.5.5 2.5 2.5 2.5M15.5 4.5c2 0 2.5 1 2.5 2.5v2.8c0 1.2.8 2 2 2.2-1.2.2-2 1-2 2.2V17c0 1.5-.5 2.5-2.5 2.5"/>""",
            2.1
        ),
        ["markdown"] = StrokeIcon("#2563EB", """<rect x="2.5" y="4.5" width="19" height="15" rx="2.5"/><path d="M6 15V9l3 3.4L12 9v6M16.5 9v6m0 0-2-2m2 2 2-2"/>""", 1.8),
        ["msbuild"] = StrokeIcon("#7C3AED", """<path d="M12 2.8 20 7.4v9.2L12 21.2 4 16.6V7.4z"/><path d="m8.8 10.2-2 1.8 2 1.8M15.2 10.2l2 1.8-2 1.8M12.7 9.2l-1.4 5.6"/>""", 1.8),
        ["xml"] = StrokeIcon("#E36209", """<path d="m8 7-5 5 5 5M16 7l5 5-5 5M13.5 5.5l-3 13"/>""", 2.0),
        ["yaml"] = StrokeIcon("#CB3869", """<path d="M4.5 6.5h4.5M12 6.5h7.5M4.5 12h6.5M14 12h5.5M4.5 17.5h4.5M12 17.5h7.5"/>""", 2.1),
        ["toml"] = StrokeIcon("#4F46E5", """<path d="M7.5 4.5H5v15h2.5M16.5 4.5H19v15h-2.5M9 9h6M12 9v7"/>""", 2.0),
        ["editorconfig"] = StrokeIcon(
            "#0EA5E9",
            """<path d="M4 7h4M12 7h8M4 12h10M18 12h2M4 17h6M14 17h6"/><circle cx="10" cy="7" r="2"/><circle cx="16" cy="12" r="2"/><circle cx="12" cy="17" r="2"/>""",
            1.8
        ),
        ["config"] = StrokeIcon(
            "#5B6B82",
            """<circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 1 1-4 0v-.09a1.65 1.65 0 0 0-1-1.51 1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06a1.65 1.65 0 0 0 .33-1.82 1.65 1.65 0 0 0-1.51-1H3a2 2 0 1 1 0-4h.09a1.65 1.65 0 0 0 1.51-1 1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06a1.65 1.65 0 0 0 1.82.33h.08a1.65 1.65 0 0 0 1-1.51V3a2 2 0 1 1 4 0v.09a1.65 1.65 0 0 0 1 1.51h.08a1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82v.08a1.65 1.65 0 0 0 1.51 1H21a2 2 0 1 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1z"/>""",
            1.7
        ),
        ["ignore"] = StrokeIcon("#7C8798", """<circle cx="12" cy="12" r="8.5"/><path d="m6.2 6.2 11.6 11.6"/>""", 1.9),
        ["exe"] = StrokeIcon("#2563EB", """<rect x="3" y="4" width="18" height="16" rx="2.5"/><path d="M3 9h18M7.5 13l2.5 2-2.5 2M12.5 17h4"/>""", 1.8),
        ["lib"] = StrokeIcon("#6366F1", """<path d="M12 3 20 7.5v9L12 21l-8-4.5v-9z"/><path d="M12 12 20 7.5M12 12v9M12 12 4 7.5"/>""", 1.8),
        ["archive"] = StrokeIcon("#B45309", """<rect x="3" y="4" width="18" height="5" rx="1.5"/><path d="M5 9v10a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V9M10 13h4"/>""", 1.8),
        ["image"] = StrokeIcon("#0D9488", """<rect x="3" y="4" width="18" height="16" rx="2"/><circle cx="8.5" cy="9.5" r="1.5"/><path d="m21 15-4.5-4.5L7 20"/>""", 1.8),
        ["svg"] = StrokeIcon(
            "#E07A24",
            """<path d="M12 3 4 19h16z"/><circle cx="12" cy="3" r="1.6" fill="#E07A24" stroke="none"/><circle cx="4" cy="19" r="1.6" fill="#E07A24" stroke="none"/><circle cx="20" cy="19" r="1.6" fill="#E07A24" stroke="none"/>""",
            1.8
        ),
        ["pdf"] = StrokeIcon("#DC2626", """<path d="M14 3H6a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V9z"/><path d="M14 3v6h6M8 14h8M8 17.5h5"/>""", 1.8),
        ["doc"] = StrokeIcon("#2563EB", """<path d="M14 3H6a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V9z"/><path d="M14 3v6h6M8 13h8M8 16.5h6"/>""", 1.8),
        ["sheet"] = StrokeIcon("#16A34A", """<rect x="3" y="4" width="18" height="16" rx="2"/><path d="M3 10h18M3 15h18M9 4v16"/>""", 1.8),
        ["ppt"] = StrokeIcon("#EA580C", """<rect x="3" y="4" width="18" height="13" rx="2"/><path d="M12 17v4M8 21h8M9 9.5h6M9 13h4"/>""", 1.8),
        ["license"] = StrokeIcon("#D97706", """<path d="M12 3 5 6v6c0 4.5 3 7.8 7 9 4-1.2 7-4.5 7-9V6z"/><path d="m9.2 12 2 2 3.8-4"/>""", 1.8),
        ["lock"] = StrokeIcon("#64748B", """<rect x="5" y="11" width="14" height="10" rx="2"/><path d="M8 11V7.5a4 4 0 0 1 8 0V11"/>""", 1.8),
        ["key"] = StrokeIcon("#CA8A04", """<circle cx="8" cy="14.5" r="4"/><path d="m11 11.5 8-8M16 6.5l2.5 2.5M18.5 4l2.5 2.5"/>""", 1.8),
        ["font"] = StrokeIcon("#9333EA", """<path d="M5 19 11 5h2l6 14M7.8 14h8.4"/>""", 1.9),
        ["audio"] = StrokeIcon("#DB2777", """<path d="M9 18V6l11-2v12"/><circle cx="6.5" cy="18" r="2.5"/><circle cx="17.5" cy="16" r="2.5"/>""", 1.8),
        ["video"] = StrokeIcon("#7C3AED", """<rect x="3" y="5" width="18" height="14" rx="2"/><path d="m10 9.5 5 2.5-5 2.5z" fill="#7C3AED" stroke="none"/>""", 1.8),
        ["patch"] = StrokeIcon("#0D9488", """<path d="M14 3H6a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V9z"/><path d="M14 3v6h6M9 13h4M11 11v4M9 17.5h4"/>""", 1.8),
    };

    static Node FileIcon(string path)
    {
        var name = Path.GetFileName(path.TrimEnd('/', '\\'));
        if (name.Length == 0)
            return Icon(L.File, 14, "muted");
        if (!ResolvedFileIcons.TryGetValue(name, out var kind))
        {
            kind = FileIconCatalog.Resolve(name);
            if (ResolvedFileIcons.Count < 1000)
                ResolvedFileIcons[name] = kind;
        }
        if (kind.StartsWith("tech:", StringComparison.Ordinal))
            return Logo(kind[5..], 14);
        if (kind == "docker")
            return Logo("docker", 14);
        if (kind == "cmake")
            return Logo("cmake", 14);
        if (CustomFileIcons.TryGetValue(kind, out var svg))
            return Icon(svg, 14);
        return Icon(kind == "file" ? L.File : L.FileText, 14, "muted");
    }
}

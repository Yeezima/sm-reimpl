using System.Text;
using System.Text.RegularExpressions;

namespace SmTool;

// smtool playtest-results: reads a filled results sheet of the refine-register playtest packs (docs/playtest-packs/) and reports which rows of
// spec/behavior.md it would update. A dry run only: it never writes the spec; the lead makes the edits by hand after review (batch
// playtest-packs-1208, owner's work order 2026-12-08). Pure text processing: the spec, the changes document and the sheet are read, nothing else.
// Also: --template prints a blank sheet for a pack (its IDs filled in), --check-packs confirms every pack ID still names a register row.

/// <summary>One row of a results sheet, keyed by the register ID.</summary>
/// <param name="Line">1-based line of the row in the sheet (CSV: its first physical line; Markdown: the row's line).</param>
public sealed record ResultRow(int Line, string Id, string Verdict, string Observed, string Units, string Method, string Clip, string Tester, string Build, string Notes);

/// <summary>What the dry run would do for one sheet row.</summary>
/// <param name="Action">"update value", "confirm", "change decision", "no update" (unclear), "no verdict" (a result without its verdict, batch 8) or "error".</param>
/// <param name="SpecLine">The spec row's line (0 when not a spec row).</param>
public sealed record ResultFinding(ResultRow Row, string Action, string Section, string Name, string Current, string Proposal, int SpecLine, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings);

public sealed class ResultsReport
{
    public List<ResultFinding> Findings { get; } = new();
    public int Skipped { get; set; }
    public List<string> SheetErrors { get; } = new();
    public int ErrorCount => SheetErrors.Count + Findings.Sum(f => f.Errors.Count);
    public int WarningCount => Findings.Sum(f => f.Warnings.Count);
}

public static class PlaytestResults
{
    /// <summary>The verdicts a sheet may carry. Blank and <c>not-tested</c> are skipped.</summary>
    public static readonly IReadOnlyList<string> Verdicts = ["same", "close", "differs", "unclear", "not-tested"];

    /// <summary>The sheet's columns, in the order the template writes them. <c>id</c> is required; the others may be missing (read as blank).</summary>
    public static readonly IReadOnlyList<string> Columns = ["id", "parameter", "who", "verdict", "observed", "units", "method", "clip", "tester", "build", "notes"];

    static readonly Regex IdRx = new(@"^(R|C)-[0-9A-F]{8}(-\d+)?$", RegexOptions.CultureInvariant);

    // ---- reading sheets ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// RFC 4180 CSV: commas, double quotes (a doubled quote is a literal one), line breaks inside quotes. Returns (line, cells) per record; blank lines are dropped.
    /// A sheet whose header row is split by semicolons (Excel's save in locales with a decimal comma) is read with semicolons instead.
    /// </summary>
    public static List<(int Line, List<string> Cells)> ParseCsv(string text)
    {
        var records = new List<(int, List<string>)>();
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        char delimiter = HeaderDelimiter(text);
        var cells = new List<string>();
        var cur = new StringBuilder();
        bool quoted = false, any = false;
        int line = 1, recordLine = 1;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { cur.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else { if (c == '\n') line++; cur.Append(c); }
                continue;
            }
            if (c == '"') { quoted = true; any = true; }
            else if (c == delimiter) { cells.Add(cur.ToString()); cur.Clear(); any = true; }
            else if (c == '\n')
            {
                cells.Add(cur.ToString()); cur.Clear();
                if (any || cells.Any(s => s.Trim().Length > 0)) records.Add((recordLine, cells));
                cells = new List<string>(); any = false; line++; recordLine = line;
            }
            else { cur.Append(c); if (!char.IsWhiteSpace(c)) any = true; }
        }
        if (quoted) throw new FormatException($"line {recordLine}: a quoted cell is not closed");
        cells.Add(cur.ToString());
        if (any || cells.Any(s => s.Trim().Length > 0)) records.Add((recordLine, cells));
        return records;
    }

    /// <summary>The header row's delimiter: a semicolon when the first non-blank line (quoted text aside) has more semicolons than commas, else a comma.</summary>
    static char HeaderDelimiter(string text)
    {
        int commas = 0, semicolons = 0;
        bool quoted = false, started = false;
        foreach (char c in text)
        {
            if (c == '"') quoted = !quoted;
            else if (quoted) continue;
            else if (c == '\n') { if (started) break; }
            else if (c == ',') commas++;
            else if (c == ';') semicolons++;
            if (!char.IsWhiteSpace(c)) started = true;
        }
        return semicolons > commas ? ';' : ',';
    }

    static string Csv(string s) => s.IndexOfAny([',', '"', '\n', '\r']) >= 0 || s != s.Trim() ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    static string NormHeader(string h) => Regex.Replace(RefineRules.Plain(h).Trim().ToLowerInvariant(), @"\s*\(.*\)$", "", RegexOptions.CultureInvariant);

    /// <summary>Reads a sheet: CSV, or (when <paramref name="markdown"/>) the first Markdown table with an ID column. Errors are added to <paramref name="errors"/>.</summary>
    public static List<ResultRow> ReadSheet(string text, bool markdown, List<string> errors)
    {
        List<(int Line, List<string> Cells)> records;
        if (markdown)
        {
            var table = MarkdownTables.Parse(text).FirstOrDefault(t => t.Header.Any(h => NormHeader(h) == "id"));
            if (table == null) { errors.Add("no Markdown table with an ID column"); return new(); }
            records = [(table.HeaderLine, table.Header.ToList())];
            records.AddRange(table.Rows.Select(r => (r.Line, r.Cells.ToList())));
        }
        else
        {
            try { records = ParseCsv(text); }
            catch (FormatException e) { errors.Add(e.Message); return new(); }
        }
        if (records.Count == 0) { errors.Add("the sheet is empty"); return new(); }
        // batch 8 (batch 6 re-review): the too-many-cells error names the sheet's own separator (a semicolon sheet's cells split at semicolons, not commas)
        string split = markdown ? "a '|'" : HeaderDelimiter(text) == ';' ? "a semicolon" : "a comma";
        var header = records[0].Cells.Select(NormHeader).ToList();
        int Col(string name) => header.IndexOf(name);
        if (Col("id") < 0) { errors.Add($"line {records[0].Line}: the header has no \"id\" column"); return new(); }
        foreach (var h in header.Where(h => h.Length > 0 && !Columns.Contains(h) && h != "#").Distinct())
            errors.Add($"line {records[0].Line}: unknown column \"{h}\" (columns: {string.Join(", ", Columns)})");
        var rows = new List<ResultRow>();
        foreach (var (line, cells) in records.Skip(1))
        {
            string Cell(string name) { int i = Col(name); return i >= 0 && i < cells.Count ? RefineRules.Plain(cells[i]).Trim() : ""; }
            if (cells.Count > header.Count && cells.Skip(header.Count).Any(c => c.Trim().Length > 0))
                errors.Add($"line {line}: {cells.Count} cells, the header has {header.Count} ({split} in a cell needs {(markdown ? "escaping" : "quotes")})");
            rows.Add(new ResultRow(line, Cell("id").ToUpperInvariant(), Cell("verdict").ToLowerInvariant(), Cell("observed"), Cell("units"), Cell("method"), Cell("clip"), Cell("tester"), Cell("build"), Cell("notes")));
        }
        return rows;
    }

    // ---- the dry run ------------------------------------------------------------------------------------------------------------------------------

    static string Words(string s) => Regex.Replace(RefineRules.Plain(s).ToLowerInvariant(), @"[^a-z0-9%°²³/]+", " ", RegexOptions.CultureInvariant).Trim();

    /// <summary>True when the sheet's units match the spec row's (empty spec units match anything; the spec cell may list several, "m/s, s").</summary>
    public static bool UnitsMatch(string specUnits, string sheetUnits)
    {
        var spec = Words(specUnits);
        if (spec.Length == 0) return true;
        var sheet = Words(sheetUnits);
        if (sheet.Length == 0) return false;
        var specParts = RefineRules.Plain(specUnits).Split([',', ';'], StringSplitOptions.RemoveEmptyEntries).Select(Words).Where(p => p.Length > 0).ToList();
        return spec == sheet || specParts.Contains(sheet) || specParts.Any(p => p.Split(' ').Contains(sheet));
    }

    /// <summary>
    /// What a filled sheet would change in the spec. Every row is checked: unknown or malformed IDs and a <c>differs</c> without an observed value are
    /// errors; conflicting verdicts for one ID are errors; missing units, method or clip and a units mismatch are warnings.
    /// </summary>
    public static ResultsReport Analyse(IReadOnlyList<ResultRow> rows, RegisterModel model, IReadOnlyList<ChangeGroup> changes)
    {
        var report = new ResultsReport();
        var tagged = model.Tagged.ToDictionary(e => e.Id);
        var appendix = model.Appendix.ToDictionary(e => e.Id);
        var changeNames = new Dictionary<string, (string Section, string Name, int Line)>();
        var ids = RefineRegister.ChangeIds(changes);
        for (int g = 0; g < changes.Count; g++)
            for (int r = 0; r < changes[g].Table.Rows.Count; r++)
                changeNames[ids[g][r]] = ((changes[g].Part + " " + changes[g].Group).Trim(), changes[g].Table.Rows[r].Cells.FirstOrDefault() ?? "", changes[g].Table.Rows[r].Line);

        // One ID tested twice: the same verdict is a repeat (warned), different verdicts or different values cannot both go in the spec.
        var tested = rows.Where(r => r.Verdict.Length > 0 && r.Verdict != "not-tested").GroupBy(r => r.Id).Where(g => g.Count() > 1).ToDictionary(g => g.Key, g => g.ToList());

        foreach (var row in rows)
        {
            var errors = new List<string>();
            var warnings = new List<string>();
            if (row.Id.Length == 0 && row.Verdict.Length == 0 && row.Observed.Length == 0) continue; // a blank line of a template
            if (row.Verdict.Length == 0 && (row.Observed.Length > 0 || row.Notes.Length > 0))
            {
                // a result written down without its verdict: not skipped silently (batch 6 review F5)
                warnings.Add("\"observed\" or \"notes\" is filled but the verdict is blank: add the verdict (same, close, differs, unclear, not-tested), or the row counts as not tested");
                report.Findings.Add(new ResultFinding(row, "no verdict", "", "", "", "no verdict: not tested until one is written", 0, errors, warnings));   // batch 8: its own group, not "unclear"
                continue;
            }
            if (row.Verdict.Length == 0 || row.Verdict == "not-tested") { report.Skipped++; continue; }
            if (!Verdicts.Contains(row.Verdict)) errors.Add($"unknown verdict \"{row.Verdict}\" (same, close, differs, unclear, not-tested)");
            if (!IdRx.IsMatch(row.Id)) errors.Add($"\"{row.Id}\" is not a register ID (R-XXXXXXXX or C-XXXXXXXX)");
            if (tested.TryGetValue(row.Id, out var dup))
            {
                bool agree = dup.All(d => d.Verdict == row.Verdict && Words(d.Observed) == Words(row.Observed));
                if (!agree) errors.Add($"{row.Id} has {dup.Count} results that disagree (lines {string.Join(", ", dup.Select(d => d.Line))}); settle on one");
                else if (dup[0] != row) warnings.Add($"repeats line {dup[0].Line}");
            }
            if (row.Verdict == "differs" && row.Observed.Length == 0) errors.Add("\"differs\" needs the original's value in \"observed\"");
            if (row.Method.Length == 0) warnings.Add("no method: say how it was measured");
            if (row.Clip.Length == 0 && row.Verdict is "same" or "close" or "differs") warnings.Add("no clip or capture reference");

            string action, section = "", name = "", current = "", proposal;
            int specLine = 0;
            // Named in the report even when the row has errors, so the reader sees which row a mistake is on.
            if (tagged.TryGetValue(row.Id, out var known) || appendix.TryGetValue(row.Id, out known)) (section, name, current, specLine) = (known.Section, known.Name, known.Value, known.Line);
            else if (changeNames.TryGetValue(row.Id, out var knownChange)) (section, name, specLine) = (knownChange.Section, knownChange.Name, knownChange.Line);
            if (errors.Count == 0 && row.Id.StartsWith("C-", StringComparison.Ordinal))
            {
                if (changeNames.ContainsKey(row.Id))
                {
                    action = "change decision";
                    proposal = row.Verdict switch
                    {
                        "same" or "close" => "the original matches ours here: the lead may record that the change is not one (docs/changes-from-original.md)",
                        "differs" => $"the original does {row.Observed}: keep or revert is the owner's decision (Part C)",
                        _ => "no update: look again",
                    };
                }
                else { errors.Add($"{row.Id} names no row of the changes document (renamed or removed?)"); action = "error"; proposal = ""; }
            }
            else if (errors.Count == 0 && known != null)
            {
                var e = known;
                if (appendix.ContainsKey(row.Id)) warnings.Add("not a playtest row (the register's appendix: " + string.Join("; ", e.Reasons) + ")");
                if (row.Units.Length == 0 && row.Observed.Length > 0 && e.Units.Length > 0) warnings.Add($"no units; the spec row uses \"{RefineRules.Plain(e.Units)}\"");
                else if (row.Observed.Length > 0 && !UnitsMatch(e.Units, row.Units)) warnings.Add($"units \"{row.Units}\" differ from the spec row's \"{RefineRules.Plain(e.Units)}\": convert, or keep the original's units and say so");
                switch (row.Verdict)
                {
                    case "same":
                    case "close":
                        action = "confirm";
                        proposal = "value kept; source + \"observed in SM1 (" + Evidence(row) + ")\"; confidence high; the kind becomes observed, so the row leaves the register"
                            + (row.Verdict == "close" && row.Observed.Length > 0 ? $"; note the original's {row.Observed} {row.Units}".TrimEnd() : "");
                        break;
                    case "differs":
                        action = "update value";
                        proposal = $"value -> {row.Observed} {row.Units}".TrimEnd() + "; source \"observed in SM1 (" + Evidence(row) + ")\"; confidence high; kind observed; the code that reads this value changes with it (and a changes-from-original row if the old value stays as ours)";
                        break;
                    default:
                        action = "no update";
                        proposal = "unclear: look again" + (row.Notes.Length > 0 ? " (" + row.Notes + ")" : "");
                        break;
                }
            }
            else
            {
                if (errors.Count == 0) errors.Add($"{row.Id} names no row of the spec (renamed, or the pack is stale: run --check-packs)");
                action = "error"; proposal = "";
            }
            if (errors.Count > 0) action = "error";
            report.Findings.Add(new ResultFinding(row, action, section, name, current, proposal, specLine, errors, warnings));
        }
        return report;
    }

    static string Evidence(ResultRow r)
    {
        var parts = new List<string>();
        if (r.Method.Length > 0) parts.Add(r.Method);
        if (r.Clip.Length > 0) parts.Add("clip " + r.Clip);
        if (r.Tester.Length > 0) parts.Add(r.Tester);
        if (r.Build.Length > 0) parts.Add("build " + r.Build);
        return parts.Count == 0 ? "no method given" : string.Join(", ", parts);
    }

    public static string Render(ResultsReport report, string sheetName, string specName, string changesName)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"playtest-results (dry run): {sheetName}; nothing is written. The lead edits {specName} by hand after review.");
        foreach (var e in report.SheetErrors) sb.AppendLine("error: " + e);
        foreach (var group in report.Findings.GroupBy(f => f.Action).OrderBy(g => Array.IndexOf(new[] { "error", "update value", "confirm", "change decision", "no update", "no verdict" }, g.Key)))
        {
            sb.AppendLine();
            sb.AppendLine(group.Key switch
            {
                "error" => "Errors (fix the sheet):",
                "update value" => "Would update the value (differs from SM1):",
                "confirm" => "Would confirm the value (same or close to SM1):",
                "change decision" => $"Deliberate changes ({changesName}; the owner decides keep or revert):",
                "no verdict" => "No verdict (counted as not tested until one is written):",   // batch 8 (batch 6 re-review): no longer under "unclear"
                _ => "No update (unclear):",
            });
            foreach (var f in group)
            {
                var where = f.SpecLine > 0 ? $"{(f.Row.Id.StartsWith("C-", StringComparison.Ordinal) ? changesName : specName)}:{f.SpecLine}" : $"sheet line {f.Row.Line}";
                sb.AppendLine($"  {f.Row.Id}  {where}  [{RefineRules.Plain(f.Section)}] {RefineRules.Plain(f.Name)}  ({f.Row.Verdict})");
                if (f.Current.Length > 0) sb.AppendLine("      now:  " + RefineRegister.Short(RefineRules.Plain(f.Current), 140));
                if (f.Row.Observed.Length > 0) sb.AppendLine($"      SM1:  {f.Row.Observed} {f.Row.Units}".TrimEnd());
                if (f.Proposal.Length > 0) sb.AppendLine("      do:   " + f.Proposal);
                foreach (var e in f.Errors) sb.AppendLine("      error: " + e);
                foreach (var w in f.Warnings) sb.AppendLine("      warning: " + w);
            }
        }
        int Count(string a) => report.Findings.Count(f => f.Action == a);
        sb.AppendLine();
        sb.AppendLine($"Summary: {Count("update value")} to update, {Count("confirm")} to confirm, {Count("change decision")} change decisions, {Count("no update")} unclear, {report.Skipped + Count("no verdict")} not tested ({Count("no verdict")} of them with a result but no verdict); {report.ErrorCount} error(s), {report.WarningCount} warning(s).");
        return sb.ToString();
    }

    // ---- packs: the template and the ID check -----------------------------------------------------------------------------------------------------

    /// <summary>The pack's index: the first table with an ID column. Returns (line, id, parameter, who, units) per row.</summary>
    public static List<(int Line, string Id, string Parameter, string Who, string Units)> PackIndex(string packText)
    {
        var table = MarkdownTables.Parse(packText).FirstOrDefault(t => t.Header.Any(h => NormHeader(h) == "id"));
        if (table == null) return new();
        var header = table.Header.Select(NormHeader).ToList();
        string Cell(MdRow r, string name) { int i = header.IndexOf(name); return i >= 0 && i < r.Cells.Count ? RefineRules.Plain(r.Cells[i]).Trim() : ""; }
        return table.Rows.Select(r => (r.Line, Cell(r, "id").ToUpperInvariant(), Cell(r, "parameter"), Cell(r, "who"), Cell(r, "units"))).ToList();
    }

    /// <summary>A blank results sheet (CSV) for a pack: one row per index row, the ID, parameter, player and units filled in.</summary>
    public static string Template(string packText)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(",", Columns)).Append('\n');
        foreach (var r in PackIndex(packText))
            sb.Append(string.Join(",", new[] { r.Id, r.Parameter, r.Who, "", "", r.Units, "", "", "", "", "" }.Select(Csv))).Append('\n');
        return sb.ToString();
    }

    /// <summary>Problems of one pack against the current register: IDs that are malformed, repeated, unknown, or no longer tagged (the row was refined or moved to the appendix).</summary>
    public static List<string> CheckPack(string packName, string packText, RegisterModel model)
    {
        var problems = new List<string>();
        var tagged = model.Tagged.Select(e => e.Id).ToHashSet();
        var appendix = model.Appendix.Select(e => e.Id).ToHashSet();
        var index = PackIndex(packText);
        if (index.Count == 0) { problems.Add($"{packName}: no index table with an ID column"); return problems; }
        foreach (var g in index.GroupBy(r => r.Id).Where(g => g.Count() > 1)) problems.Add($"{packName}:{g.First().Line}: {g.Key} is listed {g.Count()} times");
        foreach (var r in index)
        {
            if (!IdRx.IsMatch(r.Id) || !r.Id.StartsWith("R-", StringComparison.Ordinal)) problems.Add($"{packName}:{r.Line}: \"{r.Id}\" is not a spec register ID (R-XXXXXXXX)");
            else if (appendix.Contains(r.Id)) problems.Add($"{packName}:{r.Line}: {r.Id} ({r.Parameter}) is in the register's appendix now, not a playtest row");
            else if (!tagged.Contains(r.Id)) problems.Add($"{packName}:{r.Line}: {r.Id} ({r.Parameter}) is no longer in the register (refined, renamed or removed)");
            if (r.Who is not ("owner" or "tester")) problems.Add($"{packName}:{r.Line}: {r.Id}: Who must be owner or tester, not \"{r.Who}\"");
        }
        // The detail blocks must cover the index: every indexed ID has its own heading, so a tester finds the prompt.
        foreach (var r in index.Where(r => !Regex.IsMatch(packText, @"^#{2,4} .*`" + Regex.Escape(r.Id) + "`", RegexOptions.Multiline | RegexOptions.CultureInvariant)))
            problems.Add($"{packName}:{r.Line}: {r.Id} has no detail heading (### ... `{r.Id}` ...)");
        return problems;
    }

    // ---- command -----------------------------------------------------------------------------------------------------------------------------------

    const string Usage = "usage: playtest-results <sheet.csv|sheet.md> [--spec f] [--changes f] | --template <pack.md> [--out f.csv] | --check-packs [dir] [--spec f] [--changes f]";

    public static int Run(string[] args)
    {
        string[] valueFlags = ["--spec", "--changes", "--out", "--template"];
        var positional = new List<string>();
        bool checkPacks = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (valueFlags.Contains(args[i])) { if (i + 1 >= args.Length) { Console.Error.WriteLine($"playtest-results: {args[i]} needs a value"); return 2; } i++; }
            else if (args[i] == "--check-packs") checkPacks = true;
            else if (args[i].StartsWith("--", StringComparison.Ordinal)) { Console.Error.WriteLine($"playtest-results: unknown argument \"{args[i]}\" ({Usage})"); return 2; }
            else positional.Add(args[i]);
        }
        string? Opt(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var root = FindRoot();
        string Resolve(string path) => Path.IsPathRooted(path) ? path : Path.Combine(root, path);
        string Display(string path) => Path.IsPathRooted(path) ? Path.GetFileName(path) : path.Replace('\\', '/');

        var template = Opt("--template");
        if (template != null)
        {
            if (positional.Count > 0 || checkPacks) { Console.Error.WriteLine(Usage); return 2; }
            var packPath = Resolve(template);
            if (!File.Exists(packPath)) { Console.Error.WriteLine("pack not found: " + Display(template)); return 2; }
            var csv = Template(File.ReadAllText(packPath));
            var outPath = Opt("--out");
            if (outPath == null) Console.Write(csv);
            else { File.WriteAllText(Resolve(outPath), csv, new UTF8Encoding(false)); Console.WriteLine($"wrote {Display(outPath)} ({csv.Count(ch => ch == '\n') - 1} rows)"); }
            return 0;
        }

        var specArg = Opt("--spec") ?? "spec/behavior.md";
        var changesArg = Opt("--changes") ?? "docs/changes-from-original.md";
        var specPath = Resolve(specArg);
        if (!File.Exists(specPath)) { Console.Error.WriteLine("spec not found: " + Display(specArg)); return 2; }
        var changesPath = Resolve(changesArg);
        RegisterModel model;
        List<ChangeGroup> changes;
        try
        {
            model = RefineRegister.Analyse(File.ReadAllText(specPath));
            changes = RefineRegister.ChangeTables(File.Exists(changesPath) ? File.ReadAllText(changesPath) : "");
        }
        catch (InvalidOperationException e) { Console.Error.WriteLine("error: " + e.Message); return 1; }

        if (checkPacks)
        {
            if (positional.Count > 1) { Console.Error.WriteLine(Usage); return 2; }
            var dirArg = positional.Count == 1 ? positional[0] : "docs/playtest-packs";
            var dir = Resolve(dirArg);
            if (!Directory.Exists(dir)) { Console.Error.WriteLine("packs folder not found: " + Display(dirArg)); return 2; }
            int problems = 0, packs = 0, rows = 0;
            foreach (var file in Directory.GetFiles(dir, "*.md").OrderBy(f => f, StringComparer.Ordinal))
            {
                var text = File.ReadAllText(file);
                var index = PackIndex(text);
                if (index.Count == 0) continue; // the folder's README and other pages
                packs++; rows += index.Count;
                var found = CheckPack(Path.GetFileName(file), text, model);
                foreach (var p in found) Console.Error.WriteLine("error: " + p);
                problems += found.Count;
                Console.WriteLine($"  {Path.GetFileName(file)}: {index.Count} rows ({index.Count(r => r.Who == "owner")} owner, {index.Count(r => r.Who == "tester")} tester)");
            }
            Console.WriteLine(problems == 0 ? $"playtest packs check: ok ({packs} packs, {rows} rows)" : $"playtest packs check: {problems} problem(s) in {packs} packs");
            return problems == 0 ? 0 : 1;
        }

        if (positional.Count != 1) { Console.Error.WriteLine(Usage); return 2; }
        var sheetPath = Resolve(positional[0]);
        if (!File.Exists(sheetPath)) { Console.Error.WriteLine("sheet not found: " + Display(positional[0])); return 2; }
        var sheetErrors = new List<string>();
        var rowsRead = ReadSheet(File.ReadAllText(sheetPath), sheetPath.EndsWith(".md", StringComparison.OrdinalIgnoreCase), sheetErrors);
        var report = Analyse(rowsRead, model, changes);
        report.SheetErrors.AddRange(sheetErrors);
        Console.OutputEncoding = new UTF8Encoding(false); // spec values carry °, ², ×
        Console.Write(Render(report, Display(positional[0]), Display(specArg), Display(changesArg)));
        return report.ErrorCount == 0 ? 0 : 1;
    }

    static string FindRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "spec", "behavior.md"))) return d.FullName;
        return Directory.GetCurrentDirectory();
    }
}

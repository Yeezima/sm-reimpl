using SmTool;

namespace SmFormats.Tests;

/// <summary>The playtest packs' results tool (smtool playtest-results): synthetic markdown and sheets only, no repository files.</summary>
public class PlaytestResultsTests
{
    const string Spec = """
        # Spec

        ## Movement

        ### Ground speeds

        | Parameter | Value | Units | Source | Kind | Confidence |
        |---|---|---|---|---|---|
        | Walk speed | 3.6 | m/s | ours | estimate | low |
        | Run speed | 5.85 | m/s | ours | ours | low |
        | Roll distance | 8.9 | m | clip motion | interpretation | medium |
        | Eye height | 1.6 | m | install | extracted | high |
        | Probe flag | on | | test | test aid | high |
        """;

    const string Changes = """
        # Changes

        ## 1. Deliberate changes

        ### Movement

        | What | Original | Ours | Record |
        |---|---|---|---|
        | Slower movement | full speed | x 0.9 | owner |
        """;

    static readonly RegisterModel Model = RefineRegister.Analyse(Spec);
    static readonly List<ChangeGroup> ChangeGroups = RefineRegister.ChangeTables(Changes);

    // Every name is unique in its section, so the stable ID is the register's (untagged rows such as "Eye height" have one too).
    static string Id(string name) => RefineRegister.StableId("R-", "Ground speeds", name);
    static string ChangeId => RefineRegister.ChangeIds(ChangeGroups)[0][0];

    static ResultsReport Run(string csv, List<string>? errors = null)
    {
        errors ??= new();
        var rows = PlaytestResults.ReadSheet(csv, markdown: false, errors);
        var report = PlaytestResults.Analyse(rows, Model, ChangeGroups);
        report.SheetErrors.AddRange(errors);
        return report;
    }

    const string Header = "id,parameter,who,verdict,observed,units,method,clip,tester,build,notes\n";

    [Fact]
    public void Csv_reader_handles_quotes_commas_and_line_breaks()
    {
        var recs = PlaytestResults.ParseCsv("a,b\n\"x, y\",\"say \"\"hi\"\"\"\n\n\"two\nlines\",z\n");
        Assert.Equal(3, recs.Count);
        Assert.Equal(["x, y", "say \"hi\""], recs[1].Cells);
        Assert.Equal("two\nlines", recs[2].Cells[0]);
        Assert.Equal(4, recs[2].Line);
        Assert.Throws<FormatException>(() => PlaytestResults.ParseCsv("a,\"open\n"));
    }

    [Fact]
    public void Csv_reader_takes_semicolons_when_the_header_uses_them()
    {
        // Excel's CSV save in a decimal-comma locale: semicolons between cells, commas inside values
        var recs = PlaytestResults.ParseCsv("id;verdict;observed\nR-1;differs;3,9\n\"a;b\";same;\"x\"\"y\"\n");
        Assert.Equal(3, recs.Count);
        Assert.Equal(["R-1", "differs", "3,9"], recs[1].Cells);
        Assert.Equal(["a;b", "same", "x\"y"], recs[2].Cells);
        // a comma sheet whose cells hold semicolons stays a comma sheet
        Assert.Equal(["x; y", "z"], PlaytestResults.ParseCsv("a,b\nx; y,z\n")[1].Cells);
        var r = Run(Header.Replace(',', ';') + $"{Id("Walk speed")};Walk speed;tester;differs;3.9;m/s;stopwatch;clip-01.mp4;T1;b1;\n");
        Assert.Equal(0, r.ErrorCount);
        Assert.Equal("update value", Assert.Single(r.Findings).Action);
    }

    [Fact]
    public void A_result_without_a_verdict_is_warned_not_skipped_silently()
    {
        var r = Run(Header
            + $"{Id("Walk speed")},,tester,,3.9,m/s,stopwatch,clip-01.mp4,,,\n"
            + $"{Id("Run speed")},,tester,,,,,,,,felt faster in SM1\n"
            + $"{Id("Roll distance")},,tester,,,,,,,,\n");
        Assert.Equal(0, r.ErrorCount);
        Assert.Equal(1, r.Skipped);                                                  // only the blank row
        Assert.Equal(2, r.Findings.Count);
        Assert.All(r.Findings, f => Assert.Equal("no verdict", f.Action));   // batch 8: its own group, not "unclear"
        Assert.All(r.Findings, f => Assert.Contains("verdict is blank", Assert.Single(f.Warnings)));
        Assert.Equal(2, r.WarningCount);
        // B8-LAUNCH (batch 6 re-review, cosmetic): the dry run prints them under their own heading and counts them as not tested, not as unclear.
        var text = PlaytestResults.Render(r, "sheet.csv", "spec.md", "changes.md");
        Assert.Contains("No verdict (counted as not tested until one is written):", text);
        Assert.DoesNotContain("No update (unclear):", text);
        Assert.Contains("0 unclear, 3 not tested (2 of them with a result but no verdict)", text);
    }

    [Fact]
    public void Too_many_cells_names_the_sheets_own_separator_and_a_quoted_semicolon_keeps_a_comma_header()
    {
        // B8-LAUNCH (batch 6 re-review, cosmetic): a semicolon sheet's extra cells come from a semicolon, so the error says so (it said "comma").
        var semi = new List<string>();
        Run(Header.Replace(',', ';') + $"{Id("Walk speed")};Walk speed;tester;same;;;;;;;;extra;cells\n", semi);
        Assert.Contains(semi, e => e.Contains("(a semicolon in a cell needs quotes)"));
        var comma = new List<string>();
        Run(Header + $"{Id("Walk speed")},Walk speed,tester,same,,,,,,,,extra,cells\n", comma);
        Assert.Contains(comma, e => e.Contains("(a comma in a cell needs quotes)"));
        // A comma header whose quoted cell holds semicolons stays a comma sheet (the quoted ';' is not counted).
        var recs = PlaytestResults.ParseCsv("id,\"notes; and; more\",verdict\nR-1,\"a;b\",same\n");
        Assert.Equal(["id", "notes; and; more", "verdict"], recs[0].Cells);
        Assert.Equal(["R-1", "a;b", "same"], recs[1].Cells);
    }

    [Fact]
    public void Differs_proposes_the_observed_value_with_the_spec_line()
    {
        var r = Run(Header + $"{Id("Walk speed")},Walk speed,tester,differs,3.9,m/s,stopwatch over 20 m x5,clip-01.mp4 0:12,T1,b1,\n");
        Assert.Equal(0, r.ErrorCount);
        var f = Assert.Single(r.Findings);
        Assert.Equal("update value", f.Action);
        Assert.Equal("3.6", f.Current);
        Assert.Contains("value -> 3.9 m/s", f.Proposal);
        Assert.Contains("stopwatch over 20 m x5", f.Proposal);
        Assert.Equal(Model.Tagged.Single(e => e.Name == "Walk speed").Line, f.SpecLine);
        Assert.Empty(f.Warnings);
    }

    [Fact]
    public void Same_and_close_confirm_and_blank_or_not_tested_are_skipped()
    {
        var r = Run(Header
            + $"{Id("Run speed")},,owner,same,,,feel side by side,clip-02.mp4,,,\n"
            + $"{Id("Roll distance")},,tester,close,9.1,m,landmarks,clip-03.mp4,,,\n"
            + $"{Id("Walk speed")},,tester,,,,,,,,\n"
            + $"{Id("Walk speed")},,tester,not-tested,,,,,,,\n");
        Assert.Equal(0, r.ErrorCount);
        Assert.Equal(2, r.Skipped);
        Assert.All(r.Findings, f => Assert.Equal("confirm", f.Action));
        Assert.Contains("note the original's 9.1 m", r.Findings[1].Proposal);
    }

    [Fact]
    public void Errors_unknown_ids_bad_verdicts_missing_values_and_conflicts()
    {
        var walk = Id("Walk speed");
        var r = Run(Header
            + "R-00000000,,tester,same,,,m,c,,,\n"
            + "walk speed,,tester,same,,,m,c,,,\n"
            + $"{Id("Run speed")},,tester,maybe,,,m,c,,,\n"
            + $"{Id("Roll distance")},,tester,differs,,m,m,c,,,\n"
            + $"{walk},,tester,differs,3.9,m/s,m,c,,,\n"
            + $"{walk},,tester,same,,,m,c,,,\n");
        Assert.Equal(6, r.Findings.Count);
        Assert.All(r.Findings, f => Assert.Equal("error", f.Action));
        Assert.Contains("names no row of the spec", r.Findings[0].Errors[0]);
        Assert.Contains("not a register ID", r.Findings[1].Errors[0]);
        Assert.Contains("unknown verdict", r.Findings[2].Errors[0]);
        Assert.Contains("needs the original's value", r.Findings[3].Errors[0]);
        Assert.Contains("disagree", r.Findings[4].Errors[0]);
        Assert.Contains("disagree", r.Findings[5].Errors[0]);
        Assert.Equal("Walk speed", r.Findings[4].Name); // a known row is named even when its result has an error
        Assert.Equal("", r.Findings[0].Name);
    }

    [Fact]
    public void Warnings_for_units_method_clip_repeats_and_appendix_rows()
    {
        var walk = Id("Walk speed");
        var r = Run(Header
            + $"{walk},,tester,differs,14,km/h,,,,,\n"
            + $"{walk},,tester,differs,14,km/h,,,,,\n"
            + $"{Id("Probe flag")},,tester,same,,,m,c,,,\n");
        Assert.Equal(0, r.ErrorCount);
        Assert.Contains(r.Findings[0].Warnings, w => w.Contains("units \"km/h\" differ"));
        Assert.Contains(r.Findings[0].Warnings, w => w.Contains("no method"));
        Assert.Contains(r.Findings[0].Warnings, w => w.Contains("no clip"));
        Assert.Contains(r.Findings[1].Warnings, w => w.Contains("repeats line 2"));
        Assert.Contains(r.Findings[2].Warnings, w => w.Contains("appendix"));
    }

    [Fact]
    public void Change_ids_are_reported_as_decisions_not_spec_edits()
    {
        var r = Run(Header + $"{ChangeId},,owner,differs,full speed is right,,feel,clip-9,,,\n");
        var f = Assert.Single(r.Findings);
        Assert.Equal("change decision", f.Action);
        Assert.Equal("Slower movement", f.Name);
        Assert.Contains("owner's decision", f.Proposal);
    }

    [Fact]
    public void Sheet_level_errors_header_and_extra_cells()
    {
        var errors = new List<string>();
        Assert.Empty(PlaytestResults.ReadSheet("verdict,observed\nsame,1\n", false, errors));
        Assert.Contains(errors, e => e.Contains("no \"id\" column"));
        errors.Clear();
        PlaytestResults.ReadSheet("id,verdict,colour\nR-00000000,same,red,extra\n", false, errors);
        Assert.Contains(errors, e => e.Contains("unknown column \"colour\""));
        Assert.Contains(errors, e => e.Contains("needs quotes"));
    }

    [Fact]
    public void Markdown_sheets_read_like_csv()
    {
        var md = $"""
            # Results

            | ID | Verdict | Observed | Units | Method | Clip |
            |---|---|---|---|---|---|
            | `{Id("Walk speed")}` | differs | 3.9 | m/s | stopwatch | c1 |
            """;
        var errors = new List<string>();
        var rows = PlaytestResults.ReadSheet(md, markdown: true, errors);
        Assert.Empty(errors);
        var report = PlaytestResults.Analyse(rows, Model, ChangeGroups);
        Assert.Equal("update value", Assert.Single(report.Findings).Action);
    }

    [Fact]
    public void Units_match_rules()
    {
        Assert.True(PlaytestResults.UnitsMatch("m/s", "m/s"));
        Assert.True(PlaytestResults.UnitsMatch("(m/s, s)", "s"));
        Assert.True(PlaytestResults.UnitsMatch("", "anything"));
        Assert.False(PlaytestResults.UnitsMatch("m/s", "km/h"));
        Assert.False(PlaytestResults.UnitsMatch("s", ""));
    }

    static string Pack(string walkWho = "tester", bool detail = true) => $"""
        # Movement pack

        | # | ID | Parameter | Ours now | Units | Who | Method |
        |---|---|---|---|---|---|---|
        | MV-01 | `{Id("Walk speed")}` | Walk speed | 3.6 | m/s | {walkWho} | stopwatch |
        | MV-02 | `{Id("Run speed")}` | Run speed | 5.85 | m/s | owner | feel |

        ## Rows

        {(detail ? $"### MV-01 `{Id("Walk speed")}` Walk speed (tester)" : "")}

        ### MV-02 `{Id("Run speed")}` Run speed (owner)
        """;

    [Fact]
    public void Template_lists_the_pack_rows_with_blank_results()
    {
        var csv = PlaytestResults.Template(Pack());
        var recs = PlaytestResults.ParseCsv(csv);
        Assert.Equal(PlaytestResults.Columns, recs[0].Cells);
        Assert.Equal(3, recs.Count);
        Assert.Equal(Id("Walk speed"), recs[1].Cells[0]);
        Assert.Equal("tester", recs[1].Cells[2]);
        Assert.Equal("m/s", recs[1].Cells[5]);
        Assert.Equal("", recs[1].Cells[3]);
        // A filled-in template reads back: blank verdicts are skipped.
        Assert.Equal(2, Run(csv).Skipped);
    }

    [Fact]
    public void Check_pack_flags_stale_ids_bad_players_and_missing_details()
    {
        Assert.Empty(PlaytestResults.CheckPack("mv.md", Pack(), Model));
        Assert.Contains(PlaytestResults.CheckPack("mv.md", Pack(walkWho: "anyone"), Model), p => p.Contains("Who must be owner or tester"));
        Assert.Contains(PlaytestResults.CheckPack("mv.md", Pack(detail: false), Model), p => p.Contains("no detail heading"));
        var stale = Pack().Replace(Id("Walk speed"), "R-00000000");
        Assert.Contains(PlaytestResults.CheckPack("mv.md", stale, Model), p => p.Contains("no longer in the register"));
        var appendix = Pack().Replace(Id("Walk speed"), Id("Probe flag"));
        Assert.Contains(PlaytestResults.CheckPack("mv.md", appendix, Model), p => p.Contains("appendix"));
        var untagged = Pack().Replace(Id("Walk speed"), Id("Eye height"));
        Assert.Contains(PlaytestResults.CheckPack("mv.md", untagged, Model), p => p.Contains("no longer in the register"));
    }
}

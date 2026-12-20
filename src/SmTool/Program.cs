using System.Text;
using SmFormats.Obpk;

// smtool: read-only inspection of original game archives.
// Extraction only writes to the private cache (outside the repo); see docs/architecture.md.

return args switch
{
    ["list", var archive, ..] => List(archive, args.Contains("--csv")),
    ["verify", var archive] => Verify(archive),
    ["verify-all", var gameDir] => VerifyAll(gameDir),
    ["extract", var archive, var entry, var outDir] => Extract(archive, entry, outDir),
    ["m1-report", var gameDir, .. var rest] => M1Report.Run(gameDir, Opt(rest, "--discovery"), Opt(rest, "--out"), Opt(rest, "--extract")),
    ["synth-fixture", var output] => SynthFixture(output),
    ["graph-dump", .. var rest] => SmTool.GraphDump.Run(rest),
    ["sync-kills", .. var rest] => SmTool.SyncKillsCommand.Run(rest),
    ["weapon-parts", .. var rest] => SmTool.WeaponCommands.Parts(rest),
    ["bot-posts", var gameDir, .. var rest] => SmTool.NavCommands.Posts(gameDir, Opt(rest, "--map") ?? "mp_tdm_09", Opt(rest, "--cache"), rest.Contains("--grid")),
    ["nav-around", var gameDir, .. var rest] => SmTool.NavAroundCommand.Run(gameDir, rest),
    ["nav-stats", var gameDir, .. var rest] => SmTool.NavCommands.Stats(gameDir, Opt(rest, "--map") ?? "mp_tdm_09", (Opt(rest, "--class") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries), Opt(rest, "--cache"), int.TryParse(Opt(rest, "--top"), out var top) ? top : 0),
    ["maps-audit", var gameDir, .. var rest] => SmTool.MapsAuditCommand.Run(gameDir, rest),
    ["cancel-config", .. var rest] => SmTool.CancelConfigCommand.Run(rest),
    ["tuning", .. var rest] => SmTool.TuningConfigCommand.Run(rest),   // tuning-panel: list, check and apply the tuning panel's exports
    ["sound-config", .. var rest] => SmTool.SoundConfigCommand.Run(rest),
    ["refine-register", .. var rest] => SmTool.RefineRegister.Run(rest),
    ["playtest-results", .. var rest] => SmTool.PlaytestResults.Run(rest),
    ["scan-package", .. var rest] => SmTool.PackageScanCommand.Run(rest),
    ["make-tar", .. var rest] => SmTool.TarPackage.Run(rest),
    ["release-parts", .. var rest] => SmTool.ReleasePartsCommand.Run(rest),
    ["whats-new", .. var rest] => SmTool.WhatsNew.Run(rest),
    ["perks", var gameDir] => SmTool.PerkCommands.List(gameDir),
    ["bot-loadouts", var gameDir] => SmTool.BotLoadoutCommands.List(gameDir),
    ["bot-looks", var gameDir, .. var rest] => SmTool.BotLookCommands.Run(gameDir, rest),
    ["ork-balance", var gameDir, .. var rest] => SmTool.OrkCommands.Balance(gameDir, rest),
    ["ork-actions", var gameDir] => SmTool.OrkCommands.Actions(gameDir),
    ["ork-sounds", var gameDir, .. var rest] => SmTool.OrkSoundCommands.Run(gameDir, rest),
    ["melee-hit-sounds", .. var rest] => SmTool.MeleeHitSoundsCommand.Run(rest),
    ["ranged-hit-confirms", .. var rest] => SmTool.RangedConfirmsCommand.Run(rest),
    ["stalker-confirm-preview", .. var rest] => SmTool.StalkerConfirmPreviewCommand.Run(rest),
    ["listen-page", .. var rest] => SmTool.ListenPageCommand.Run(rest),
#if SM_EXTRAS
    ["exec-cues", .. var execRest] => SmTool.ExecutionCuesCommand.Run(execRest),   // executions sound (src/SmTool/Extras/Executions/; Fable review 2: inside SM_EXTRAS)
    ["musou-sounds", var musouDir, .. var musouRest] => SmTool.MusouSoundCommands.Run(musouDir, musouRest),
    ["map", .. var mapRest] => SmTool.MapCommand.Run(mapRest),
    ["dreadnought-dump", .. var dreadRest] => SmTool.DreadnoughtDumpCommand.Run(dreadRest),
    ["ork-blood", var bloodDir] => SmTool.OrkBloodCommand.Run(bloodDir),
    ["ashfall-plan", .. var planRest] => SmTool.AshfallPlanCommand.Run(planRest),
    ["ashfall-clash", .. var clashRest] => SmTool.AshfallClashCommand.Run(clashRest),
    ["ashfall-kit-collision", .. var kitRest] => SmTool.AshfallKitCollisionCommand.Run(kitRest),
    ["ashfall-kit-files"] => SmTool.AshfallKitFilesCommand.Run(),
    ["ashfall-kit-bake-scales", .. var bakeRest] => SmTool.AshfallKitBakeScalesCommand.Run(bakeRest),
    ["ashfall-kit-stairs", .. var stairRest] => SmTool.AshfallKitStairsCommand.Run(stairRest),
    ["musou-guard-route", .. var routeRest] => SmTool.MusouGuardRouteCommand.Run(routeRest),
    ["musou-army-routes", .. var armyRest] => SmTool.MusouArmyRoutesCommand.Run(armyRest),
    ["musou-guard-vantage", .. var vantageRest] => SmTool.MusouGuardVantageCommand.Run(vantageRest),
    ["spear-rig-dump", .. var rigRest] => SmTool.SpearRigDumpCommand.Run(rigRest),
    ["melee-rig-export", .. var meleeRigRest] => SmTool.MeleeRigExportCommand.Run(meleeRigRest),   // melee overhaul M0 spike 3 (authoring aid, private output)
#if SM_WARFRONT
    ["warfront-maps", .. var warfrontMapsRest] => SmTool.WarfrontMapsCommand.Run(warfrontMapsRest),
    ["warfront-tuning", .. var wfTuneRest] => SmTool.WarfrontTuningCommand.Run(wfTuneRest),
    ["warfront-hq", .. var wfHqRest] => SmTool.WarfrontHqCommand.Run(wfHqRest),
    ["warfront-guards", .. var wfGuardsRest] => SmTool.WarfrontGuardsCommand.Run(wfGuardsRest),
#endif
#endif
    ["weapon-dps", var gameDir, .. var rest] => SmTool.DpsCommands.Run(gameDir, rest),
    ["melee-steps", var gameDir, .. var rest] => SmTool.MeleeStepsCommand.Run(gameDir, rest),
    ["hitbox-probe", var gameDir, .. var rest] => SmTool.HitboxCommands.Probe(gameDir, rest),
    ["race-parity", var gameDir, .. var rest] => SmTool.ParityCommands.Run(gameDir, rest),
    ["armour-audit", var gameDir, .. var rest] => SmTool.ArmourAuditCommand.Run(gameDir, rest),
    ["built-mask-bench", var gameDir, .. var rest] => SmTool.BuiltMaskCommand.Run(gameDir, rest),
    ["fx-smoke", var gameDir, .. var rest] => SmTool.FxSmokeCommands.Run(gameDir, rest),
    ["fx-dump", var gameDir, .. var rest] => SmTool.FxDumpCommands.Run(gameDir, rest),
    ["map-emissive", var gameDir, .. var rest] => SmTool.MapEmissiveCommand.Run(gameDir, rest),
    ["gfx-dump", var gameDir, .. var rest] => SmTool.GfxDumpCommand.Run(gameDir, rest),
    [var dump, .. var rest] when dump is "baf-dump" or "locale" or "customization-dump" && SmTool.DumpCommands.Run(dump, rest) is var dumpCode && dumpCode >= 0 => dumpCode,
    [var audio, .. var rest] when audio.StartsWith("audio-") && AudioCommands.Run(audio, rest) is var code && code >= 0 => code,
    _ => Usage(),
};

static int Usage()
{
    Console.Error.WriteLine("""
        usage:
          smtool list <archive.oppc> [--csv]        list entries (path, size, offset)
          smtool verify <archive.oppc>              parse table and decompress everything, report consistency
          smtool verify-all <game-dir>              verify every OBPK archive under a folder, with timings
          smtool extract <archive.oppc> <entry-path|#index> <cache-dir>
                                                    copy one entry into the private cache (paths can repeat;
                                                    #index picks one exactly, see list --csv)
          smtool m1-report <game-dir> [--discovery <report.json>] [--out <file.md>] [--extract <cache-dir>]
                                                    run the M1 acceptance checks and write a Markdown summary
          smtool nav-stats <game-dir|auto> [--map mp_tdm_09] [--class assault,raptor] [--cache <dir>]
                                                    build or read the test bots' navigation graphs per side (and jump links); sizes and timings
          smtool ashfall-plan [--out plan.svg]      Musou Mode's generated battlefield (Ashfall Citadel) as a top-down SVG plan (default: the private cache's previews folder)
          smtool ashfall-kit-collision [--source <dir>] [--res 40] [--max-boxes 32] [--out <file>] [--report <file>] [--obj-dir <dir>]
          smtool ashfall-kit-stairs [--source <dir>] [--out <file>]   the walkable kit models' stairs found in their meshes -> AshfallKitStairs.g.cs (late batch F)
                                                    fits collision boxes to each Ashfall kit model (owner's library, read only); writes AshfallKitCollision.g.cs, a report and OBJs
          smtool perks <game-dir|auto>              the perks: upgrade strings, classes, simulation status, perk variants (M43)
          smtool bot-loadouts <game-dir|auto>       the owner's fixed bot loadouts resolved against every class (2026-11-07; Faithful and Extended, perk status)
          smtool bot-looks <game-dir|auto> [--list] the bots' chapter and armour data checked against the customizer catalogue (2026-12-02)
          smtool armour-audit <game-dir|auto> [--all] [--packages]
                                                    every class's default look, every armour set worn whole and every offered piece of both races,
                                                    resolved and loaded as the client draws them: what fails, explained gaps, free-hanging cloth
          smtool scan-package [--against <dir>]... [--against-install <game-dir|auto>] [--secrets <config.json>]... [--secrets-env]
                              [--require-install] [--require-secrets] [--require-pack] [--profile binary] [--index-cache <dir> [--rehash]] <zip|tar.gz|folder|file>...
                                                    the release content guard: fails (exit 1) when a package holds game data, private files, user paths or secrets;
                                                    exit 2 when an input could not be used (missing folder, unreadable secrets file, install required but not indexed);
                                                    --index-cache keeps the comparison trees' fingerprints there (path, size, write time, 7 days; ignored inside a tree); --rehash uses none
          smtool release-parts build <playtest folder> --parts-dir <dir> --manifest <x.parts.json> --tag <t> --version <v> [--commit <sha>] [--built <date>]
          smtool release-parts plan <x.parts.json> --remote <assets.json> [--digest <asset>=<sha256>]... [--write <x.parts.json>]
                                                    a release in parts (docs/releasing.md "Parts"): build the part zips and the manifest; plan which parts the
                                                    parts release lacks (UPLOAD/REUSE lines) and write the manifest with the reused zips' hashes
          smtool make-tar <folder> <out.tar.gz> --prefix <top folder> [--exec a,b,...]
                                                    the Linux server package (tar.gz keeps the 0755 mode of the listed files)
          smtool ork-balance <game-dir|auto> [--mode parity|data|both]
                                                    the Ork Boy's balance (Ork O4): data, Tactical reference, rule, factor and result per stat,
                                                    the sustained-damage checks, hit-volume areas and the config hashes with and without the Ork
          smtool dreadnought-dump [<game-dir|auto>]  the Musou Dreadnought's data from the install (body, weapons, arm, sprint, buff, entrance), each number with its source entry (D0)
          smtool ork-blood <game-dir|auto>          Musou Mode's original blood: the Ork's dismemberment table, the points' effects, each MP weapon's dismemberment types
          smtool ork-actions <game-dir|auto>        the Ork's action clips and timings (Ork O7b / O7c): reactions, reload, recoil, toss release, death clips, choppa, charge, hop
          smtool sync-kills [--game <dir>] [--attacker <archive>:<entry>]... [--victim <archive>:<entry>]... [--graph <pattern>] [--no-victims] [--no-geometry] [--all-tags]
                                            the install's sync kills (executions, docs/executions-coverage.md): every attacker move with clips, timing tags,
                                            interaction events, alignment and root motion; the victim states those events enter (read-only)
          smtool exec-cues [--game <dir>] [--row <id>] [--all-banks] [--files <regex>]
                                            every execution row's original cues (docs/executions-cues.md): the attacker's and victim's Action tags in
                                            seconds and what each sets off in the blueprints' and wargear's triggered_actions (sounds, speech, effects)
          smtool ork-sounds <game-dir|auto> [--clips] [--all-tags]
                                                    the Ork Boy's sounds and barks (Ork O8): each sound and speech command of the boy's blueprint and
                                                    wargear resolved against the banks (voices per post, the speech bank's line for his voice), and the
                                                    behaviour tags of the boy rig's clips with what binds them
          smtool weapon-dps <game-dir|auto> [--range m] [--all] [--data]
                                                    body-shot DPS (burst, sustained; health scale and against a full marine) of the bolters and
                                                    bolt pistols with their perk variants, and the owner's overrides (OwnerBalance) before and after
          smtool race-parity <game-dir|auto> [--raw] [--fx-colours [word]]
                                                    each Chaos wargear and its loyalist twin: present in the install, the differences of the simulation's specs before and
                                                    after parity (after must be 0), the class defaults and the config hashes; --raw also lists the files' differing values;
                                                    --fx-colours [plasma] prints the hue of every effect those weapons play (weapons task A)
          smtool fx-dump <game-dir|auto> <name|word>... [--list] [--fields]
                                                    fx/impact-pass: the element tree of each named effect (--list: effect names containing each word)
          smtool fx-smoke <game-dir|auto> [--map mp_tdm_09] [--all] [--textures]
                                                    fx/no-smoke: every effect the multiplayer client plays with the smoke, dust, mist and haze sprites the client no
                                                    longer draws (SmokeRules) and what each keeps; --textures sums them per atlas texture
          smtool cancel-config list | diff FILE [--against FILE2] | apply FILE [--out config/cancel-table.json]
                                                    the owner's exported cancel tables (F8 panel): list the exports folder, show in plain words what a file changes
                                                    against the shipped default, or make it the release default (config/cancel-table.json)
          smtool refine-register [--spec spec/behavior.md] [--changes docs/changes-from-original.md] [--out docs/refine-register.md] [--check]
                                                    write the human-playtest checklist of every estimate, guess and interpretation in the spec;
                                                    --check writes nothing and exits 1 on malformed rows, rows with no kind, confidence or source, empty cells in the
                                                    changes document, or a missing or stale register (--list-untagged prints the rows no rule tagged)
          smtool playtest-results <sheet.csv|sheet.md> [--spec f] [--changes f] | --template <pack.md> [--out f.csv] | --check-packs [docs/playtest-packs]
                                                    playtest packs (docs/playtest-packs): a dry run over a filled results sheet that lists which spec rows it would
                                                    update (nothing is written; exits 1 on sheet errors); --template prints a pack's blank sheet; --check-packs
                                                    confirms every pack ID still names a register row
          smtool synth-fixture <out.oppc>           write a synthetic archive (no original data) for tooling tests
          smtool baf-dump <archive.oppc|folder> [--package <regex>] [--entry <regex>] [--list] [--grep <regex>] [--depth <n>] [--under <a/b>] [--locale] [--game <dir>]
                                                    print BAF attribute files of an archive as trees (--list: names only;
                                                    --grep: only entries whose name or string value matches, with their table path;
                                                    --locale annotates text ids with the English text; --under starts at a sub-table)
          smtool locale <id|lo-hi|regex> [...] [--language english] [--game <dir>]
                                                    look up localised text by id (numbers), an id range (e.g. 104200-104300) or search it (regex)

        audio (Wwise; reads streamingaudio/*.pck read-only; --game <dir> overrides install detection):
          smtool audio-list <file.pck> [--all] [--names <list.txt>]
                                                    banks, embedded/streamed wem counts, events with known names
          smtool audio-event <event-name|0xID> [--packages a,b] [--names <list.txt>]
                                                    resolve an event across the MP banks down to its .wem IDs
          smtool audio-decode <wem-id|event-name> [--out <dir>] [--no-wav] [--packages a,b]
                                                    decode to .ogg (+ .wav) in %LOCALAPPDATA%\sm-reimpl\cache\audio\
                                                    (first use downloads ww2ogg's codebook library, hash-checked)
          smtool audio-verify <streamingaudio-dir>  parse every package and bank, report HIRC decoding coverage
          smtool melee-hit-sounds [--game <dir>] [--out <dir>] [--render] [--count k]   what the data plays on every melee hit (table.txt; --render: WAV previews + index.html in the private cache)
          smtool ranged-hit-confirms [--game <dir>] [--out <dir>] [--count k]   the shooter hit-confirm event of every MP gun, now (soft) and planned (data) as WAV previews
          smtool stalker-confirm-preview [--game <dir>] [--out <dir>] [--count k]   the Stalker / Daemon Eye Bolter's hit confirm before and after sound/stalker-hit-confirm (Classic, Musou) as WAV previews
          smtool listen-page [--game <dir>] [--out <dir>] [--count k]   curated listen.html: per weapon, NOW and PLANNED players
          smtool audio-render <event> [--out <dir>] [--seed n] [--count k] [--material armour|flesh] [--local] [--mono]   offline WAV preview of one post (no 3D attenuation, no bus effects)
          smtool audio-coverage [--map <name>]       M26b: sound triggers of the MP files and the map, resolved against the banks
        """);
    return 2;
}

static int List(string path, bool csv)
{
    using var a = ObpkArchive.Open(path);
    if (csv) Console.WriteLine("index,path,group,size,offset,unknown,extra_hex");
    foreach (var e in a.Entries)
    {
        string p = e.Path(a.GroupName(e));
        Console.WriteLine(csv
            ? $"{e.Index},{Csv(p)},{Csv(a.GroupName(e))},{e.Size},{e.Offset},0x{e.Unknown:X8},{Convert.ToHexString(e.Extra)}"
            : $"{e.Size,12} {p}");
    }
    PrintWarnings(a);
    return 0;
}

static int Verify(string path)
{
    using var a = ObpkArchive.Open(path);
    long total = 0;
    var sigs = new Dictionary<string, string>();
    a.ReadEntries(_ => true, (e, data) =>
    {
        total += data.Length;
        sigs.TryAdd(a.GroupName(e), Signature(data));
    });
    Console.WriteLine($"version={a.Header.Version} entries={a.Entries.Count} groups={a.Groups.Count} decompressed={total} header_says={a.Header.DecompressedSize}");
    foreach (var (g, s) in sigs.OrderBy(kv => kv.Key)) Console.WriteLine($"  {g,-24} first bytes: {s}");
    PrintWarnings(a);
    return a.Warnings.Count == 0 && total == a.Header.DecompressedSize ? 0 : 1;
}

static int VerifyAll(string dir)
{
    int ok = 0, bad = 0;
    var head = new byte[5];
    foreach (var path in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
    {
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            if (fs.Read(head) < 5 || !ObpkArchive.HasMagic(head)) continue;
        string rel = Path.GetRelativePath(dir, path).Replace('\\', '/');
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var a = ObpkArchive.Open(path);
            long total = 0;
            a.ReadEntries(_ => true, (_, d) => total += d.Length);
            bool pass = a.Warnings.Count == 0 && total == a.Header.DecompressedSize;
            Console.WriteLine($"{(pass ? "OK  " : "WARN")} {rel} entries={a.Entries.Count} decompressed={total} ms={sw.ElapsedMilliseconds}");
            foreach (var w in a.Warnings.Take(5)) Console.WriteLine($"     {w}");
            if (pass) ok++; else bad++;
        }
        catch (Exception ex) { Console.WriteLine($"FAIL {rel}: {ex.Message}"); bad++; }
    }
    Console.WriteLine($"archives ok={ok} not-ok={bad}");
    return bad == 0 && ok > 0 ? 0 : 1;
}

static int Extract(string path, string entryPath, string outDir)
{
    using var a = ObpkArchive.Open(path);
    ObpkEntry? entry;
    if (entryPath.StartsWith('#'))
    {
        if (!int.TryParse(entryPath.AsSpan(1), out int index)) { Console.Error.WriteLine($"Bad entry index: {entryPath}"); return 2; }
        entry = a.Entries.ElementAtOrDefault(index);
    }
    else entry = a.Entries.FirstOrDefault(e => string.Equals(e.Path(a.GroupName(e)), entryPath, StringComparison.OrdinalIgnoreCase));
    if (entry is null) { Console.Error.WriteLine($"Entry not found: {entryPath}"); return 1; }
    // The cache must be neither inside the game folder nor an ancestor of it.
    string? full = CacheWriter.Write(a, path, entry, outDir, CacheWriter.FindInstallRoot(path), out string? refusal);
    if (full is null) { Console.Error.WriteLine($"Refusing: {refusal}."); return 1; }
    Console.WriteLine($"wrote {entry.Size} bytes -> {full}");
    return 0;
}

static int SynthFixture(string output)
{
    var files = new SyntheticObpkWriter.File[]
    {
        new("dcm", "synthetic_mesh", Encoding.ASCII.GetBytes("SYNTHETIC-MESH")),
        new("dds", "synthetic_tex", Encoding.ASCII.GetBytes("DDS |synthetic"), "art/"),
        new("attr_pc", "synthetic_weapon", [0, 1, 2, 3]),
    };
    File.WriteAllBytes(output, SyntheticObpkWriter.Build(files));
    Console.WriteLine($"wrote synthetic fixture {output}");
    return 0;
}

static string? Opt(string[] rest, string name)
{
    int i = Array.IndexOf(rest, name);
    return i >= 0 && i + 1 < rest.Length ? rest[i + 1] : null;
}

static string Signature(ReadOnlySpan<byte> d)
{
    var head = d[..Math.Min(16, d.Length)];
    var ascii = new string(head.ToArray().Select(b => b is >= 32 and < 127 ? (char)b : '.').ToArray());
    return $"{Convert.ToHexString(head)}  {ascii}";
}

static string Csv(string s) => s.IndexOfAny([',', '"', '\n']) < 0 ? s : "\"" + s.Replace("\"", "\"\"") + "\"";

static void PrintWarnings(ObpkArchive a)
{
    foreach (var w in a.Warnings.Take(20)) Console.Error.WriteLine($"warning: {w}");
    if (a.Warnings.Count > 20) Console.Error.WriteLine($"warning: ...{a.Warnings.Count - 20} more");
}

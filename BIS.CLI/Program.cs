using System.CommandLine;
using System.CommandLine.Parsing;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using BIS.Core;
using BIS.Core.Config;
using BIS.P3D;
using BIS.P3D.Conversion;
using BIS.P3D.Export;
using BIS.PBO.Deobfuscator.Format;
using BIS.SQF;
using BIS.Stringtable;
using BIS.PBO;
using BIS.PBO.Deobfuscator;
using BIS.PBO.Deobfuscator.Profiles.Specialized;
using BIS.WRP;
using BIS.RTM;
using BIS.RTM.Conversion;
using BIS.PAK;
using BIS.PAK.Models;
using BIS.ALB;
using BIS.EBO;
using BIS.Core.Streams;
using Spectre.Console;

var root = new RootCommand("BIS file format CLI tool")
{
    new Command("p3d", "P3D model operations")
    {
        new Command("validate", "Validate a P3D file")
        {
            new Argument<FileInfo>("path", "Path to .p3d file").ExistingOnly(),
        },
        new Command("info", "Show P3D file information")
        {
            new Argument<FileInfo>("path", "Path to .p3d file").ExistingOnly(),
        },
        new Command("convert", "Convert P3D between ODOL and MLOD")
        {
            new Argument<FileInfo>("path", "Path to .p3d file").ExistingOnly(),
            new Option<FileInfo?>(["--output", "-o"], "Output path"),
            new Option<bool>(["--no-sidecars"], "ODOL→MLOD: do not write model.cfg and embedded .rvmat files"),
            new Option<DirectoryInfo?>(["--rvmat-root"], "ODOL→MLOD: root folder for embedded .rvmat files (default: output folder)"),
        },
        new Command("roundtrip", "Round-trip to verify conversion")
        {
            new Argument<FileInfo>("path", "Path to .p3d file").ExistingOnly(),
        },
        new Command("export", "Export a P3D model(s) to Blender .blend format")
        {
            new Argument<string>("path", "Path to .p3d file, or directory of already-extracted P3D files for batch export"),
            new Option<DirectoryInfo?>(["--output", "-o"], "Output directory for .blend file(s)"),
            new Option<FileInfo?>(["--model-cfg"], "Path to model.cfg for skeleton/armature import"),
        },
        new Command("retx", "Re-texture a P3D model via Blender")
        {
            new Argument<FileInfo>("path", "Path to .p3d file to re-texture").ExistingOnly(),
            new Option<FileInfo>("--remap", "Path to JSON remap config file") { IsRequired = true },
            new Option<FileInfo?>(["--output", "-o"], "Output .p3d path (default: overwrites input)"),
            new Option<DirectoryInfo?>(["--texture-dir", "-td"], "Load PAA textures from this directory into Blender via armaio"),
            new Option<string?>(["--lod"], "LOD type filter: view, shadow, geometry (default: all LODs)"),
        },
    },
    new Command("paa", "PAA texture operations")
    {
        new Command("analyze", "Analyze a PAA file")
        {
            new Argument<FileInfo>("path", "Path to .paa file").ExistingOnly(),
        },
        new Command("suggest", "Suggest optimal PAA format")
        {
            new Argument<FileInfo>("path", "Path to .paa file").ExistingOnly(),
        },
    },
    new Command("pbo", "PBO archive operations")
    {
        new Command("list", "List PBO contents")
        {
            new Argument<FileInfo>("path", "Path to .pbo file").ExistingOnly(),
            new Option<bool>(["--raw", "-r"], "Show original (un-deobfuscated) filenames"),
        },
        new Command("extract", "Extract PBO contents")
        {
            new Argument<FileInfo>("path", "Path to .pbo file").ExistingOnly(),
            new Option<DirectoryInfo?>(["--output-dir", "-o"], "Output directory (default: a folder with the PBO name, next to the PBO file)"),
            new Option<bool>(["--raw", "-r"], "Extract with original (un-deobfuscated) filenames"),
            new Option<bool>(["--match-textures", "-m"], "After extraction, match orphan .paa files against known textures by pixel content"),
            new Option<bool>(["--fuzzy-match", "-fm"], () => true, "After extraction and exact-match, match orphan .paa files against known textures by structural similarity (same layout, different colors) [default: on]"),
            new Option<bool>(["--export-blender", "-b"], "Export models as Blender scripts with PNG textures alongside extracted files"),
            new Option<FileInfo?>(["--retx"], "JSON remap config for batch re-texturing all .p3d models after extraction"),
            new Option<FileInfo?>(["--model-cfg"], "Path to model.cfg for skeleton/armature import"),
            new Option<bool>(["--no-sidecars"], "Do not rebuild model.cfg and embedded .rvmat files from binarized .p3d"),
            new Option<bool>(["--keep-binarized"], "Keep .p3d, config.bin and .rvmat in binarized format while still deobfuscating paths"),
        },
        new Command("pack", "Pack a directory into a PBO file")
        {
            new Argument<DirectoryInfo>("path", "Source directory to pack").ExistingOnly(),
            new Option<FileInfo?>(["--output", "-o"], "Output .pbo path"),
            new Option<string?>(["--prefix", "-p"], () => null, "Prefix property (defaults to directory name)"),
            new Option<bool>(["--compress", "-c"], "Enable LZSS compression for files >= 1024 bytes"),
        },
    },
    new Command("config", "Config file operations")
    {
        new Command("info", "Inspect a binarized (raP) or text config file")
        {
            new Argument<FileInfo>("path", "Path to config/rvmat/bisurf/bikb/sqm/fsm file").ExistingOnly(),
        },
        new Command("convert", "Convert a binarized (raP) config/material/mission file to Arma text")
        {
            new Argument<FileInfo>("path", "Path to binarized (raP) or text file").ExistingOnly(),
            new Option<FileInfo?>(["--output", "-o"], "Output file path (default: .cpp for .bin, else <name>.debin<ext>)"),
        },
        new Command("serialize", "Serialize a config .cpp file to standard format")
        {
            new Argument<FileInfo>("path", "Path to .cpp config file").ExistingOnly(),
            new Option<FileInfo?>(["--output", "-o"], "Output file path") { IsRequired = true },
        },
    },
    new Command("wrp", "WRP terrain operations")
    {
        new Command("info", "Show WRP terrain info")
        {
            new Argument<FileInfo>("path", "Path to .wrp file").ExistingOnly(),
        },
        new Command("convert", "Debinarize an OPRW .wrp terrain to editable 8WVR (+ .wrp.cfg)")
        {
            new Argument<FileInfo>("path", "Path to .wrp file").ExistingOnly(),
            new Option<FileInfo?>(["--output", "-o"], "Output .wrp path (default: <name>.debin.wrp)"),
            new Option<bool>(["--no-sidecars"], "Do not write companion .wrp.cfg metadata file"),
        },
    },
    new Command("rtm", "RTM animation operations")
    {
        new Command("info", "Show RTM animation info")
        {
            new Argument<FileInfo>("path", "Path to .rtm file").ExistingOnly(),
        },
        new Command("convert", "Debinarize a BMTR .rtm animation to RTM_0101 (+ RTM_MDAT / .rtm.cfg)")
        {
            new Argument<FileInfo>("path", "Path to .rtm file").ExistingOnly(),
            new Option<FileInfo?>(["--output", "-o"], "Output .rtm path (default: <name>.debin.rtm)"),
            new Option<FileInfo?>(["--model-cfg"], "Path to model.cfg for skeleton hierarchy"),
            new Option<FileInfo?>(["--pivots"], "Path to pivots .p3d (e.g. ManSkeleton_Pivots.p3d)"),
            new Option<bool>(["--no-sidecars"], "Do not write companion .rtm.cfg metadata file"),
        },
    },
    new Command("pak", "PAK archive operations")
    {
        new Command("list", "List PAK archive contents")
        {
            new Argument<FileInfo>("path", "Path to .pak file").ExistingOnly(),
        },
    },
    new Command("ebo", "EBO encrypted PBO operations")
    {
        new Command("info", "Show EBO file info")
        {
            new Argument<FileInfo>("path", "Path to .ebo file").ExistingOnly(),
            new Option<string?>(["--rc4-key", "-k"], "RC4 decryption key (hex string)"),
        },
    },
    new Command("alb", "ALB album operations")
    {
        new Command("info", "Show ALB album info")
        {
            new Argument<FileInfo>("path", "Path to .alb file").ExistingOnly(),
        },
    },
    new Command("lint", "Lint and diagnostic operations")
    {
        new Command("config", "Lint config files (.cpp/.hpp) — accepts files or directories")
        {
            new Argument<string>("path", "Path to config file or directory").LegalFilePathsOnly(),
            new Option<bool>(["--json", "-j"], "Output as JSON"),
            new Option<bool>(["--exit-code", "-e"], "Exit 1 if any issues found (CI mode)"),
            new Option<bool>(["--fix"], "Apply auto-fixes to fixable issues"),
            new Option<string[]>(["--search-dirs", "-s"], "Additional include search directories"),
        },
        new Command("stringtable", "Lint stringtable XML files — accepts files or directories")
        {
            new Argument<string>("path", "Path to stringtable.xml or directory").LegalFilePathsOnly(),
            new Option<bool>(["--json", "-j"], "Output as JSON"),
            new Option<bool>(["--exit-code", "-e"], "Exit 1 if any issues found (CI mode)"),
        },
        new Command("preprocessor", "Preprocess and show preprocessor warnings")
        {
            new Argument<string>("path", "Path to config file or directory").LegalFilePathsOnly(),
            new Option<bool>(["--json", "-j"], "Output as JSON"),
            new Option<bool>(["--exit-code", "-e"], "Exit 1 if any issues found (CI mode)"),
        },
        new Command("sqf", "Lint SQF script files — accepts files or directories")
        {
            new Argument<string>("path", "Path to .sqf file or directory").LegalFilePathsOnly(),
            new Option<bool>(["--json", "-j"], "Output as JSON"),
            new Option<bool>(["--exit-code", "-e"], "Exit 1 if any issues found (CI mode)"),
            new Option<bool>(["--fix"], "Apply auto-fixes to fixable issues (tab→spaces, command case, etc.)"),
        },
        new Command("pbo", "Lint PBO archive files — accepts files or directories")
        {
            new Argument<string>("path", "Path to .pbo file or directory").LegalFilePathsOnly(),
            new Option<bool>(["--json", "-j"], "Output as JSON"),
            new Option<bool>(["--exit-code", "-e"], "Exit 1 if any issues found (CI mode)"),
        },
        },
    new Command("fmt", "Format SQF source files")
    {
        new Command("sqf", "Format SQF script files — accepts files or directories")
        {
            new Argument<string>("path", "Path to .sqf file or directory").LegalFilePathsOnly(),
            new Option<bool>(["--check", "-c"], "Check mode: exit 1 if any file would change (no writes)"),
        },
    },
};

foreach (var cmd in root.Children.OfType<Command>())
{
    foreach (var sub in cmd.Children.OfType<Command>())
    {
        sub.SetHandler(ctx =>
        {
            try
            {
                var parse = ctx.ParseResult;
                var name = $"{cmd.Name} {sub.Name}";
                switch (name)
                {
                    case "p3d validate": HandleP3DValidate(GetFileArg(sub.Arguments.First(), parse).FullName); break;
                    case "p3d info": HandleP3DInfo(GetFileArg(sub.Arguments.First(), parse).FullName); break;
                    case "p3d convert": HandleP3DConvert(GetFileArg(sub.Arguments.First(), parse).FullName, GetOptVal<FileInfo?>(sub, parse, "--output"), !GetOptVal<bool>(sub, parse, "--no-sidecars"), GetOptVal<DirectoryInfo?>(sub, parse, "--rvmat-root")); break;
                    case "p3d roundtrip": HandleP3DRoundtrip(GetFileArg(sub.Arguments.First(), parse).FullName); break;
                    case "p3d export": HandleP3DExport(GetPathArg(sub.Arguments.First(), parse), GetOptVal<DirectoryInfo?>(sub, parse, "--output"), GetOptVal<FileInfo?>(sub, parse, "--model-cfg")); break;
                    case "p3d retx": HandleP3DRetexture(GetFileArg(sub.Arguments.First(), parse).FullName, GetOptVal<FileInfo>(sub, parse, "--remap"), GetOptVal<FileInfo?>(sub, parse, "--output"), GetOptVal<DirectoryInfo?>(sub, parse, "--texture-dir"), GetOptVal<string?>(sub, parse, "--lod")); break;
                    case "paa analyze": HandlePAAAnalyze(GetFileArg(sub.Arguments.First(), parse).FullName); break;
                    case "paa suggest": HandlePAASuggest(GetFileArg(sub.Arguments.First(), parse).FullName); break;
                    case "pbo list": HandlePBOList(GetFileArg(sub.Arguments.First(), parse).FullName, GetOptVal<bool>(sub, parse, "--raw")); break;
                    case "pbo extract": HandlePBOExtract(GetFileArg(sub.Arguments.First(), parse).FullName, GetOptVal<DirectoryInfo?>(sub, parse, "--output-dir"), GetOptVal<bool>(sub, parse, "--raw"), GetOptVal<bool>(sub, parse, "--match-textures"), GetOptVal<bool>(sub, parse, "--export-blender"), GetOptVal<bool>(sub, parse, "--fuzzy-match"), GetOptVal<FileInfo?>(sub, parse, "--retx"), GetOptVal<FileInfo?>(sub, parse, "--model-cfg"), !GetOptVal<bool>(sub, parse, "--no-sidecars"), GetOptVal<bool>(sub, parse, "--keep-binarized")); break;
                    case "pbo pack": HandlePBOPack(GetDirArg(sub.Arguments.First(), parse).FullName, GetOptVal<FileInfo>(sub, parse, "--output"), GetOptVal<string?>(sub, parse, "--prefix"), GetOptVal<bool>(sub, parse, "--compress")); break;
                    case "config info": HandleConfigInfo(GetFileArg(sub.Arguments.First(), parse).FullName); break;
                    case "config convert": HandleConfigConvert(GetFileArg(sub.Arguments.First(), parse).FullName, GetOptVal<FileInfo?>(sub, parse, "--output")); break;
                    case "config serialize": HandleConfigSerialize(GetFileArg(sub.Arguments.First(), parse).FullName, GetOptVal<FileInfo>(sub, parse, "--output")); break;
                    case "lint config":
                        ctx.ExitCode = LintConfigBatch(GetPathArg(sub.Arguments.First(), parse),
                            GetOptVal<bool>(sub, parse, "--json"),
                            GetOptVal<bool>(sub, parse, "--exit-code"),
                            GetOptVal<bool>(sub, parse, "--fix"),
                            GetOptVal<string[]>(sub, parse, "--search-dirs"));
                        break;
                    case "lint stringtable":
                        ctx.ExitCode = LintStringtableBatch(GetPathArg(sub.Arguments.First(), parse),
                            GetOptVal<bool>(sub, parse, "--json"),
                            GetOptVal<bool>(sub, parse, "--exit-code"));
                        break;
                    case "lint preprocessor":
                        ctx.ExitCode = LintPreprocessorBatch(GetPathArg(sub.Arguments.First(), parse),
                            GetOptVal<bool>(sub, parse, "--json"),
                            GetOptVal<bool>(sub, parse, "--exit-code"));
                        break;
                    case "lint sqf":
                        ctx.ExitCode = LintSqfBatch(GetPathArg(sub.Arguments.First(), parse),
                            GetOptVal<bool>(sub, parse, "--json"),
                            GetOptVal<bool>(sub, parse, "--exit-code"),
                            GetOptVal<bool>(sub, parse, "--fix"));
                        break;
                    case "lint pbo":
                        ctx.ExitCode = LintPboBatch(GetPathArg(sub.Arguments.First(), parse),
                            GetOptVal<bool>(sub, parse, "--json"),
                            GetOptVal<bool>(sub, parse, "--exit-code"));
                        break;
                    case "fmt sqf":
                        ctx.ExitCode = HandleFmtSqf(GetPathArg(sub.Arguments.First(), parse),
                            GetOptVal<bool>(sub, parse, "--check"));
                        break;
                    case "wrp info": HandleWRPInfo(GetFileArg(sub.Arguments.First(), parse).FullName); break;
                    case "wrp convert": HandleWRPConvert(GetFileArg(sub.Arguments.First(), parse).FullName, GetOptVal<FileInfo?>(sub, parse, "--output"), !GetOptVal<bool>(sub, parse, "--no-sidecars")); break;
                    case "rtm info": HandleRTMInfo(GetFileArg(sub.Arguments.First(), parse).FullName); break;
                    case "rtm convert": HandleRTMConvert(GetFileArg(sub.Arguments.First(), parse).FullName, GetOptVal<FileInfo?>(sub, parse, "--output"), GetOptVal<FileInfo?>(sub, parse, "--model-cfg"), GetOptVal<FileInfo?>(sub, parse, "--pivots"), !GetOptVal<bool>(sub, parse, "--no-sidecars")); break;
                    case "pak list": HandlePAKList(GetFileArg(sub.Arguments.First(), parse).FullName); break;
                    case "ebo info": HandleEBOInfo(GetFileArg(sub.Arguments.First(), parse).FullName, GetOptVal<string?>(sub, parse, "--rc4-key")); break;
                    case "alb info": HandleALBInfo(GetFileArg(sub.Arguments.First(), parse).FullName); break;
                }
            }
            catch (Exception ex)
            {
                Terminal.ErrorCard("Error", ex.Message);
                ctx.ExitCode = 1;
            }
        });
    }
}

return await root.InvokeAsync(args);

// ─── Argument/option helpers ───

static FileInfo GetFileArg(Argument arg, ParseResult parse)
{
    return parse.GetValueForArgument((Argument<FileInfo>)arg)!;
}

static DirectoryInfo GetDirArg(Argument arg, ParseResult parse)
{
    return parse.GetValueForArgument((Argument<DirectoryInfo>)arg)!;
}

static string GetPathArg(Argument arg, ParseResult parse)
{
    return parse.GetValueForArgument((Argument<string>)arg)!;
}

static T GetOptVal<T>(Command cmd, ParseResult parse, string alias)
{
    var opt = cmd.Options.OfType<Option<T>>().First(o => o.Aliases.Contains(alias));
    return parse.GetValueForOption(opt)!;
}

// ─── Batch lint helpers ───

static string[] DiscoverFiles(string path, string pattern)
{
    if (File.Exists(path))
        return [path];
    if (Directory.Exists(path))
        return Directory.GetFiles(path, pattern, SearchOption.AllDirectories);
    Terminal.Error($"'{path}' is not a file or directory");
    return [];
}

static void PrintSummary(string label, int fileCount, int issueCount, long elapsedMs)
{
    var time = elapsedMs > 0 ? $"{elapsedMs / 1000.0:F1}s" : "";
    var files = fileCount == 1 ? "file" : "files";
    var issues = issueCount == 1 ? "issue" : "issues";
    if (issueCount == 0)
        Terminal.SuccessCard($"{label} Lint OK", $"{fileCount} {files} linted, no issues found  ·  {time}");
    else
        Terminal.ErrorCard($"{label} Lint: {issueCount} {issues}", $"{fileCount} {files} linted, {issueCount} {issues} found  ·  {time}");
}

// ─── Batch handlers ───

static int LintConfigBatch(string path, bool json, bool exitCode, bool fix, string[]? searchDirs)
{
    var files = DiscoverFiles(path, "*.cpp")
        .Concat(DiscoverFiles(path, "*.hpp"))
        .Concat(DiscoverFiles(path, "*.ext"))
        .Distinct()
        .ToArray();
    if (files.Length == 0) return exitCode ? 1 : 0;

    var allDiagnostics = new List<object>();
    var tableRows = new List<(string Code, string Severity, string Color, string Message, string File, string Location)>();
    var sw = Stopwatch.StartNew();
    var fixedCount = 0;

    void ProcessOne(string file)
    {
        try
        {
            var source = File.ReadAllText(file);
            var resolver = new DefaultIncludeResolver(searchDirs ?? []);
            var parser = new ConfigParser();
            var config = parser.ParseFile(file, resolver);

            var preDiags = parser.PreprocessorDiagnostics;
            if (preDiags != null)
            {
                foreach (var d in preDiags)
                {
                    if (json)
                        allDiagnostics.Add(new { code = d.Code, severity = "Warning", message = d.Message, file = d.File, line = d.Line, path = "" });
                    else
                        tableRows.Add((d.Code, "Warning", "yellow", d.Message, d.File, $"line {d.Line}"));
                }
            }

            var linter = new ConfigLinter();
            var diags = linter.Lint(config, source);

            if (fix && diags.Any(d => d.Fix != null))
            {
                var fixedSource = ConfigLinter.ApplyFixes(source, diags);
                if (fixedSource != source)
                {
                    File.WriteAllText(file, fixedSource);
                    fixedCount++;
                    source = fixedSource;
                    resolver = new DefaultIncludeResolver(searchDirs ?? []);
                    parser = new ConfigParser();
                    config = parser.ParseFile(file, resolver);
                    linter = new ConfigLinter();
                    diags = linter.Lint(config, source);
                }
            }

            foreach (var d in diags)
            {
                if (json)
                    allDiagnostics.Add(new { code = d.Code, severity = d.Severity.ToString(), message = d.Message, file = d.File, line = d.Line, path = d.Path });
                else
                {
                    var color = d.Severity.ToString() switch
                    {
                        "Error" => "red",
                        "Warning" => "yellow",
                        "Help" => "blue",
                        _ => "white"
                    };
                    tableRows.Add((d.Code, d.Severity.ToString(), color, d.Message, d.File, $"line {d.Line}"));
                }
            }
        }
        catch (Exception ex)
        {
            if (json)
                allDiagnostics.Add(new { code = "PARSE", severity = "Error", message = ex.Message, file, line = 0, path = "" });
            else
                tableRows.Add(("PARSE", "Error", "red", ex.Message, file, "line 0"));
        }
    }

    if (files.Length > 1)
        Terminal.Progress($"Linting {files.Length} config files...", files.Length, task =>
        {
            foreach (var file in files)
            {
                ProcessOne(file);
                task.Increment(1);
            }
        });
    else
        foreach (var file in files) ProcessOne(file);
    sw.Stop();

    if (json)
    {
        Console.WriteLine(JsonSerializer.Serialize(allDiagnostics, new JsonSerializerOptions { WriteIndented = true }));
    }
    else if (tableRows.Count > 0)
    {
        Terminal.Table(["Code", "Severity", "Message", "File", "Location"],
            tableRows.Select(r => new[]
            {
                r.Code,
                $"[{r.Color}]{r.Severity}[/]",
                Terminal.MarkupEncode(r.Message),
                Terminal.MarkupEncode(r.File),
                r.Location
            }));
    }

    if (fixedCount > 0)
        Terminal.Success($"{fixedCount} file(s) auto-fixed.");

    var total = json ? allDiagnostics.Count : tableRows.Count;
    PrintSummary("config", files.Length, total, sw.ElapsedMilliseconds);
    return exitCode && total > 0 ? 1 : 0;
}

static int LintStringtableBatch(string path, bool json, bool exitCode)
{
    var files = DiscoverFiles(path, "stringtable.xml");
    if (files.Length == 0) return exitCode ? 1 : 0;

    var allDiagnostics = new List<object>();
    var tableRows = new List<(string Code, string Severity, string Color, string Message, string File, string Location)>();
    var sw = Stopwatch.StartNew();

    void ProcessOne(string file)
    {
        try
        {
            var table = StringtableXml.Load(file);
            var linter = new StringtableLinter();
            var diags = linter.Lint(table);

            foreach (var d in diags)
            {
                if (json)
                    allDiagnostics.Add(new { code = d.Code, severity = d.Severity.ToString(), message = d.Message, keyId = d.KeyId, package = d.Package, language = d.Language, file });
                else
                {
                    var color = d.Severity.ToString() switch
                    {
                        "Error" => "red",
                        "Warning" => "yellow",
                        "Help" => "blue",
                        _ => "white"
                    };
                    var loc = !string.IsNullOrEmpty(d.KeyId) ? d.KeyId : "(unknown)";
                    if (!string.IsNullOrEmpty(d.Package)) loc = $"{d.Package}/{loc}";
                    if (!string.IsNullOrEmpty(d.Language)) loc = $"{loc}[{d.Language}]";
                    tableRows.Add((d.Code, d.Severity.ToString(), color, d.Message, file, loc));
                }
            }
        }
        catch (Exception ex)
        {
            if (json)
                allDiagnostics.Add(new { code = "PARSE", severity = "Error", message = ex.Message, file, keyId = "", package = "", language = "" });
            else
                tableRows.Add(("PARSE", "Error", "red", ex.Message, file, "—"));
        }
    }

    if (files.Length > 1)
        Terminal.Progress($"Linting {files.Length} stringtable files...", files.Length, task =>
        {
            foreach (var file in files)
            {
                ProcessOne(file);
                task.Increment(1);
            }
        });
    else
        foreach (var file in files) ProcessOne(file);
    sw.Stop();

    if (json)
    {
        Console.WriteLine(JsonSerializer.Serialize(allDiagnostics, new JsonSerializerOptions { WriteIndented = true }));
    }
    else if (tableRows.Count > 0)
    {
        Terminal.Table(["Code", "Severity", "Message", "File", "Location"],
            tableRows.Select(r => new[]
            {
                r.Code,
                $"[{r.Color}]{r.Severity}[/]",
                Terminal.MarkupEncode(r.Message),
                Terminal.MarkupEncode(r.File),
                r.Location
            }));
    }

    var total = json ? allDiagnostics.Count : tableRows.Count;
    PrintSummary("stringtable", files.Length, total, sw.ElapsedMilliseconds);
    return exitCode && total > 0 ? 1 : 0;
}

static int LintPreprocessorBatch(string path, bool json, bool exitCode)
{
    var files = DiscoverFiles(path, "*.cpp")
        .Concat(DiscoverFiles(path, "*.hpp"))
        .Concat(DiscoverFiles(path, "*.ext"))
        .Distinct()
        .ToArray();
    if (files.Length == 0) return exitCode ? 1 : 0;

    var allDiagnostics = new List<object>();
    var tableRows = new List<(string Code, string Severity, string Color, string Message, string File, string Location)>();
    var sw = Stopwatch.StartNew();

    void ProcessOne(string file)
    {
        try
        {
            var resolver = new DefaultIncludeResolver([]);
            var preprocessor = new ConfigPreprocessor(resolver);
            var _ = preprocessor.Preprocess(file);
            var diags = preprocessor.Diagnostics;

            foreach (var d in diags)
            {
                if (json)
                    allDiagnostics.Add(new { code = d.Code, message = d.Message, file = d.File, line = d.Line });
                else
                    tableRows.Add((d.Code, "Warning", "yellow", d.Message, d.File, $"line {d.Line}"));
            }
        }
        catch (Exception ex)
        {
            if (json)
                allDiagnostics.Add(new { code = "PARSE", severity = "Error", message = ex.Message, file, line = 0 });
            else
                tableRows.Add(("PARSE", "Error", "red", ex.Message, file, "line 0"));
        }
    }

    if (files.Length > 1)
        Terminal.Progress($"Preprocessing {files.Length} config files...", files.Length, task =>
        {
            foreach (var file in files)
            {
                ProcessOne(file);
                task.Increment(1);
            }
        });
    else
        foreach (var file in files) ProcessOne(file);
    sw.Stop();

    if (json)
    {
        Console.WriteLine(JsonSerializer.Serialize(allDiagnostics, new JsonSerializerOptions { WriteIndented = true }));
    }
    else if (tableRows.Count > 0)
    {
        Terminal.Table(["Code", "Severity", "Message", "File", "Location"],
            tableRows.Select(r => new[]
            {
                r.Code,
                $"[{r.Color}]{r.Severity}[/]",
                Terminal.MarkupEncode(r.Message),
                Terminal.MarkupEncode(r.File),
                r.Location
            }));
    }

    var total = json ? allDiagnostics.Count : tableRows.Count;
    PrintSummary("config", files.Length, total, sw.ElapsedMilliseconds);
    return exitCode && total > 0 ? 1 : 0;
}

static int LintSqfBatch(string path, bool json, bool exitCode, bool fix = false)
{
    var files = DiscoverFiles(path, "*.sqf");
    if (files.Length == 0) return exitCode ? 1 : 0;

    var allDiagnostics = new List<object>();
    var tableRows = new List<(string Code, string Severity, string Color, string Message, string File, string Location)>();
    var sw = Stopwatch.StartNew();
    var fixedCount = 0;

    void ProcessOne(string file)
    {
        try
        {
            var source = File.ReadAllText(file);
            var tokens = new SqfTokenizer(source, file).Tokenize();
            var parsed = new SqfParser(tokens).ParseFile(source);
            var linter = new SqfLinter();
            var diags = linter.Lint(parsed);

            // Apply fixes if requested
            if (fix && diags.Any(d => d.Fix != null))
            {
                var fixedSource = SqfLinter.ApplyFixes(source, diags);
                if (fixedSource != source)
                {
                    File.WriteAllText(file, fixedSource);
                    fixedCount++;
                    // Re-lint to get post-fix diagnostic state for reporting
                    tokens = new SqfTokenizer(fixedSource, file).Tokenize();
                    parsed = new SqfParser(tokens).ParseFile(fixedSource);
                    linter = new SqfLinter();
                    diags = linter.Lint(parsed);
                }
            }

            foreach (var d in diags)
            {
                if (json)
                    allDiagnostics.Add(new { code = d.Code, severity = d.Severity.ToString(), message = d.Message, file = d.File, line = d.Line, column = d.Column });
                else
                {
                    var color = d.Severity.ToString() switch
                    {
                        "Error" => "red",
                        "Warning" => "yellow",
                        "Help" => "blue",
                        _ => "white"
                    };
                    tableRows.Add((d.Code, d.Severity.ToString(), color, d.Message, d.File, $"{d.Line}:{d.Column}"));
                }
            }
        }
        catch (Exception ex)
        {
            if (json)
                allDiagnostics.Add(new { code = "PARSE", severity = "Error", message = ex.Message, file, line = 0, column = 0 });
            else
                tableRows.Add(("PARSE", "Error", "red", ex.Message, file, "0:0"));
        }
    }

    if (files.Length > 1)
        Terminal.Progress($"Linting {files.Length} SQF files...", files.Length, task =>
        {
            foreach (var file in files)
            {
                ProcessOne(file);
                task.Increment(1);
            }
        });
    else
        foreach (var file in files) ProcessOne(file);
    sw.Stop();

    if (json)
    {
        Console.WriteLine(JsonSerializer.Serialize(allDiagnostics, new JsonSerializerOptions { WriteIndented = true }));
    }
    else if (tableRows.Count > 0)
    {
        Terminal.Table(["Code", "Severity", "Message", "File", "Location"],
            tableRows.Select(r => new[]
            {
                r.Code,
                $"[{r.Color}]{r.Severity}[/]",
                Terminal.MarkupEncode(r.Message),
                Terminal.MarkupEncode(r.File),
                r.Location
            }));
    }

    if (fixedCount > 0)
        Terminal.Success($"{fixedCount} file(s) auto-fixed.");

    var total = json ? allDiagnostics.Count : tableRows.Count;
    PrintSummary("SQF", files.Length, total, sw.ElapsedMilliseconds);
    return exitCode && total > 0 ? 1 : 0;
}

static int LintPboBatch(string path, bool json, bool exitCode)
{
    var files = DiscoverFiles(path, "*.pbo");
    if (files.Length == 0) return exitCode ? 1 : 0;

    var allDiagnostics = new List<object>();
    var tableRows = new List<(string Code, string Severity, string Color, string Message, string File, string Location)>();
    var sw = Stopwatch.StartNew();

    void ProcessOne(string file)
    {
        try
        {
            var pbo = new PBO(file);
            var linter = new PboLinter();
            var diags = linter.Lint(pbo);

            foreach (var d in diags)
            {
                if (json)
                    allDiagnostics.Add(new { code = d.Code, severity = d.Severity.ToString(), message = d.Message, entryName = d.EntryName, file });
                else
                {
                    var color = d.Severity.ToString() switch
                    {
                        "Error" => "red",
                        "Warning" => "yellow",
                        "Help" => "blue",
                        _ => "white"
                    };
                    var loc = string.IsNullOrEmpty(d.EntryName) ? "—" : d.EntryName;
                    tableRows.Add((d.Code, d.Severity.ToString(), color, d.Message, file, loc));
                }
            }
        }
        catch (Exception ex)
        {
            if (json)
                allDiagnostics.Add(new { code = "PARSE", severity = "Error", message = ex.Message, file, entryName = "" });
            else
                tableRows.Add(("PARSE", "Error", "red", ex.Message, file, "—"));
        }
    }

    if (files.Length > 1)
        Terminal.Progress($"Linting {files.Length} PBO files...", files.Length, task =>
        {
            foreach (var file in files)
            {
                ProcessOne(file);
                task.Increment(1);
            }
        });
    else
        foreach (var file in files) ProcessOne(file);
    sw.Stop();

    if (json)
    {
        Console.WriteLine(JsonSerializer.Serialize(allDiagnostics, new JsonSerializerOptions { WriteIndented = true }));
    }
    else if (tableRows.Count > 0)
    {
        Terminal.Table(["Code", "Severity", "Message", "File", "Location"],
            tableRows.Select(r => new[]
            {
                r.Code,
                $"[{r.Color}]{r.Severity}[/]",
                Terminal.MarkupEncode(r.Message),
                Terminal.MarkupEncode(r.File),
                r.Location
            }));
    }

    var total = json ? allDiagnostics.Count : tableRows.Count;
    PrintSummary("PBO", files.Length, total, sw.ElapsedMilliseconds);
    return exitCode && total > 0 ? 1 : 0;
}

// ─── Single file handlers (p3d/paa/pbo) ───

static void HandleP3DValidate(string path)
{
    var result = P3DValidator.Analyse(path);
    var validColor = result.IsValid ? "green" : "red";

    Terminal.Card("p3d validate", t =>
    {
        t.AddRow(new Markup($"  [bold grey]Valid:[/] [{validColor}]{result.IsValid}[/]"));
        var formatName = result.IsODOL ? "ODOL" : result.IsMLOD ? "MLOD" : "Unknown";
        t.AddRow(new Markup($"  [bold grey]Format:[/]  {formatName} v{result.Version}"));
        t.AddRow(new Markup($"  [bold grey]LODs:[/]    {result.LodCount}"));
        t.AddRow(new Markup($"  [bold grey]Verts:[/]   {Terminal.FormatCount(result.TotalVertices)}"));
        t.AddRow(new Markup($"  [bold grey]Faces:[/]   {Terminal.FormatCount(result.TotalFaces)}"));

        if (result.Issues.Count > 0)
        {
            t.AddRow(new Markup(""));
            Terminal.Section("Issues");
            t.AddRow(new Markup(""));
            foreach (var issue in result.Issues)
                t.AddRow(new Markup($"  [yellow]{issue.Severity}:[/]  {issue.Code}  {Terminal.MarkupEncode(issue.Message)}"));
        }

        t.AddRow(new Markup(""));
        Terminal.Section("LODs");
        t.AddRow(new Markup(""));
        var lodHeader = new Table().Border(TableBorder.None).HideHeaders()
            .AddColumn("")
            .AddColumn("Resolution")
            .AddColumn("Type")
            .AddColumn("Verts")
            .AddColumn("Faces")
            .AddColumn("Tex.");
        foreach (var lod in result.LODs)
        {
            lodHeader.AddRow(
                new Markup("  "),
                new Markup($"{lod.Resolution:F3}"),
                new Markup($"[deepskyblue2]{lod.TypeName}[/]"),
                new Markup(Terminal.FormatCount(lod.VertexCount)),
                new Markup(Terminal.FormatCount(lod.FaceCount)),
                new Markup(lod.TextureCount.ToString()));
        }
        t.AddRow(lodHeader);
    });
}

static void HandleP3DInfo(string path)
{
    using var stream = File.OpenRead(path);
    var p3d = new BIS.P3D.P3D(stream);

    var format = p3d.IsODOLFormat ? "ODOL" : p3d.IsMLODFormat ? "MLOD" : "Unknown";

    Terminal.Card("p3d info", t =>
    {
        t.AddRow(new Markup($"  [bold grey]File:[/]     {Terminal.MarkupEncode(Path.GetFileName(path))}"));
        t.AddRow(new Markup($"  [bold grey]Format:[/]   [deepskyblue2]{format}[/]"));
        t.AddRow(new Markup($"  [bold grey]Version:[/]  {p3d.Version}"));

        if (p3d.ModelInfo != null)
        {
            t.AddRow(new Markup($"  [bold grey]Class:[/]    {Terminal.MarkupEncode(p3d.ModelInfo.Class?.ToString() ?? "—")}"));
            t.AddRow(new Markup($"  [bold grey]Map:[/]      {Terminal.MarkupEncode(p3d.ModelInfo.MapType.ToString())}"));
        }

        t.AddRow(new Markup(""));
        Terminal.Section($"LODs ({p3d.LODs.Count()})");
        t.AddRow(new Markup(""));
        var lodTable = new Table().Border(TableBorder.None).HideHeaders()
            .AddColumn("")
            .AddColumn("Resolution")
            .AddColumn("Verts")
            .AddColumn("Faces")
            .AddColumn("Textures");
        foreach (var lod in p3d.LODs)
        {
            var texs = lod.GetTextures()?.ToArray() ?? [];
            var texStr = texs.Length > 0
                ? string.Join(", ", texs.Take(3)) + (texs.Length > 3 ? $" [dim]+{texs.Length - 3} more[/]" : "")
                : "[dim](none)[/]";
            lodTable.AddRow(
                new Markup("  "),
                new Markup($"{lod.Resolution:F3}"),
                new Markup(Terminal.FormatCount((int)lod.VertexCount)),
                new Markup(Terminal.FormatCount(lod.FaceCount)),
                new Markup(texStr));
        }
        t.AddRow(lodTable);
    });
}

static void HandleP3DConvert(string path, FileInfo? output, bool sidecars = true, DirectoryInfo? rvmatRoot = null)
{
    using var stream = File.OpenRead(path);
    var p3d = new BIS.P3D.P3D(stream);
    var outPath = output?.FullName ?? Path.ChangeExtension(path, p3d.IsODOLFormat ? ".mlod" : ".odol");

    Terminal.Card("p3d convert", t =>
    {
        if (p3d.ODOL != null)
        {
            var mlod = BIS.P3D.Conversion.ODOL2MLOD.Convert(p3d.ODOL);
            mlod.WriteToFile(outPath, true);
            t.AddRow(new Markup($"  ODOL → MLOD:  [green]{Terminal.MarkupEncode(outPath)}[/]"));
            t.AddRow(new Markup($"  LODs:         {mlod.Lods.Length}"));

            if (sidecars)
            {
                var outDir = Path.GetDirectoryName(Path.GetFullPath(outPath)) ?? ".";
                var cfgText = ModelCfgBuilder.Extract(path, p3d.ODOL);
                if (cfgText != null)
                {
                    // Arma reads <model>.cfg first, then model.cfg. Do not overwrite an existing model.cfg.
                    var cfgPath = Path.Combine(outDir, "model.cfg");
                    if (File.Exists(cfgPath))
                        cfgPath = Path.Combine(outDir, Path.GetFileNameWithoutExtension(path) + ".cfg");
                    File.WriteAllText(cfgPath, cfgText);
                    t.AddRow(new Markup($"  model.cfg:    [green]{Terminal.MarkupEncode(cfgPath)}[/]"));
                }

                var root = rvmatRoot?.FullName ?? outDir;
                int written = 0;
                foreach (var (matPath, mat) in RvmatExtractor.CollectMaterials(p3d.ODOL))
                {
                    if (IsSyntheticMaterial(matPath)) continue;
                    var target = SafeCombine(root, matPath);
                    if (target == null || File.Exists(target)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.WriteAllText(target, RvmatExtractor.Serialize(mat));
                    written++;
                }
                if (written > 0)
                    t.AddRow(new Markup($"  .rvmat:       [green]{written}[/] written under {Terminal.MarkupEncode(root)}"));
            }
        }
        else if (p3d.MLOD != null)
        {
            var odol = BIS.P3D.Conversion.MLOD2ODOL.Convert(p3d.MLOD);
            using var outStream = File.Create(outPath);
            var writer = new BIS.Core.Streams.BinaryWriterEx(outStream);
            odol.Write(writer);
            t.AddRow(new Markup($"  MLOD → ODOL:  [green]{Terminal.MarkupEncode(outPath)}[/]"));
            t.AddRow(new Markup($"  LODs:         {odol.Lods.Length}"));
        }
        else
        {
            t.AddRow(new Markup($"  [red]Unknown P3D format — cannot convert[/]"));
        }
    });
}

static void HandleP3DRoundtrip(string path)
{
    using var stream = File.OpenRead(path);
    var p3d = new BIS.P3D.P3D(stream);

    Terminal.Card("p3d roundtrip", t =>
    {
        if (p3d.ODOL != null)
        {
            var mlod = BIS.P3D.Conversion.ODOL2MLOD.Convert(p3d.ODOL);
            var odol = BIS.P3D.Conversion.MLOD2ODOL.Convert(mlod);
            bool ok = odol.Lods.Length == p3d.ODOL.Lods.Length;
            if (ok)
            {
                foreach (var origLod in p3d.ODOL.Lods)
                {
                    var roundtripLod = odol.Lods.FirstOrDefault(l => l.Resolution == origLod.Resolution);
                    if (roundtripLod == null || roundtripLod.Vertices.Count != origLod.Vertices.Count)
                    {
                        ok = false;
                        break;
                    }
                }
            }
            var resultColor = ok ? "green" : "red";
            var resultText = ok ? "OK" : "MISMATCH";
            t.AddRow(new Markup($"  ODOL → MLOD → ODOL:  [{resultColor}]{resultText}[/]"));
            t.AddRow(new Markup($"  LODs:  {p3d.ODOL.Lods.Length} → {odol.Lods.Length}"));

            var lodsTable = new Table().Border(TableBorder.None).HideHeaders()
                .AddColumn("")
                .AddColumn("Resolution")
                .AddColumn("Verts (orig)")
                .AddColumn("Verts (rt)");
            foreach (var origLod in p3d.ODOL.Lods)
            {
                var roundtripLod = odol.Lods.FirstOrDefault(l => l.Resolution == origLod.Resolution);
                if (roundtripLod != null)
                    lodsTable.AddRow(new Markup("  "), new Markup($"{origLod.Resolution:F3}"),
                        new Markup(Terminal.FormatCount(origLod.Vertices.Count)),
                        new Markup(Terminal.FormatCount(roundtripLod.Vertices.Count)));
            }
            t.AddRow(new Markup(""));
            t.AddRow(lodsTable);
        }
        else if (p3d.MLOD != null)
        {
            var odol = BIS.P3D.Conversion.MLOD2ODOL.Convert(p3d.MLOD);
            var mlod = BIS.P3D.Conversion.ODOL2MLOD.Convert(odol);
            bool ok = mlod.Lods.Length == p3d.MLOD.Lods.Length;
            if (ok)
            {
                foreach (var origLod in p3d.MLOD.Lods)
                {
                    var roundtripLod = mlod.Lods.FirstOrDefault(l => l.Resolution == origLod.Resolution);
                    if (roundtripLod == null || roundtripLod.Points.Length != origLod.Points.Length)
                    {
                        ok = false;
                        break;
                    }
                }
            }
            var resultColor = ok ? "green" : "red";
            var resultText = ok ? "OK" : "MISMATCH";
            t.AddRow(new Markup($"  MLOD → ODOL → MLOD:  [{resultColor}]{resultText}[/]"));
            t.AddRow(new Markup($"  LODs:  {p3d.MLOD.Lods.Length} → {mlod.Lods.Length}"));

            var lodsTable = new Table().Border(TableBorder.None).HideHeaders()
                .AddColumn("")
                .AddColumn("Resolution")
                .AddColumn("Points (orig)")
                .AddColumn("Points (rt)");
            foreach (var origLod in p3d.MLOD.Lods)
            {
                var roundtripLod = mlod.Lods.FirstOrDefault(l => l.Resolution == origLod.Resolution);
                if (roundtripLod != null)
                    lodsTable.AddRow(new Markup("  "), new Markup($"{origLod.Resolution:F3}"),
                        new Markup(Terminal.FormatCount(origLod.Points.Length)),
                        new Markup(Terminal.FormatCount(roundtripLod.Points.Length)));
            }
            t.AddRow(new Markup(""));
            t.AddRow(lodsTable);
        }
    });
}

static void HandleP3DExport(string path, DirectoryInfo? outputDir, FileInfo? modelCfg = null)
{
    Terminal.Card("p3d export", t =>
    {
        if (Directory.Exists(path))
        {
            string outDir = outputDir?.FullName ?? Path.Combine(path, "_blender");
            string? modelCfgPath = modelCfg?.FullName;
            if (modelCfgPath != null)
                t.AddRow(new Markup($"  [grey]model.cfg:[/]  {Terminal.MarkupEncode(modelCfgPath)}"));
            t.AddRow(new Markup($"  [bold grey]Source:[/]   {Terminal.MarkupEncode(path)}"));
            t.AddRow(new Markup($"  [bold grey]Output:[/]   {Terminal.MarkupEncode(outDir)}"));
            Terminal.Section("Exporting to Blender...");
            var task = BlenderHelper.ExportAsync(path, outDir);
            int count = task.GetAwaiter().GetResult();
            if (count > 0)
                t.AddRow(new Markup($"  [green]Blender batch export complete[/]  ({Terminal.FormatCount(count)} batch(es))"));
            else
                t.AddRow(new Markup($"  [red]Blender batch export failed[/]"));
        }
        else if (File.Exists(path))
        {
            string outDir = outputDir?.FullName ?? Path.Combine(Path.GetDirectoryName(path) ?? ".", "_blender");
            string? modelCfgPath = modelCfg?.FullName;
            if (modelCfgPath != null)
                t.AddRow(new Markup($"  [grey]model.cfg:[/]  {Terminal.MarkupEncode(modelCfgPath)}"));
            t.AddRow(new Markup($"  [bold grey]File:[/]     {Terminal.MarkupEncode(Path.GetFileName(path))}"));
            t.AddRow(new Markup($"  [bold grey]Output:[/]   {Terminal.MarkupEncode(outDir)}"));
            Terminal.Section("Exporting to Blender...");
            var task = BlenderHelper.ExportSingleAsync(path, outDir, modelCfgPath);
            bool ok = task.GetAwaiter().GetResult();
            if (ok)
                t.AddRow(new Markup($"  [green]Blender export complete[/]"));
            else
                t.AddRow(new Markup($"  [red]Blender export failed[/]"));
        }
        else
        {
            t.AddRow(new Markup($"  [red]'{Terminal.MarkupEncode(path)}' is not a file or directory[/]"));
        }
    });
}

static void HandleP3DRetexture(string path, FileInfo remapFile, FileInfo? output, DirectoryInfo? textureDir = null, string? lodFilter = null)
{
    string outputPath = output?.FullName ?? path;

    Terminal.Card("p3d re-texture", t =>
    {
        t.AddRow(new Markup($"  [bold grey]Model:[/]    {Terminal.MarkupEncode(Path.GetFileName(path))}"));
        t.AddRow(new Markup($"  [bold grey]Remap:[/]    {Terminal.MarkupEncode(remapFile.FullName)}"));
        t.AddRow(new Markup($"  [bold grey]Output:[/]   {Terminal.MarkupEncode(outputPath)}"));
        if (lodFilter != null)
            t.AddRow(new Markup($"  [bold grey]LODs:[/]     [deepskyblue2]{Terminal.MarkupEncode(lodFilter)}[/]"));

        Terminal.Section("Generating Blender script...");
        string scriptPath = RetextureExport.GenerateRetextureScript(path, remapFile.FullName, outputPath, textureDir?.FullName, lodFilter);
        t.AddRow(new Markup($"  Script:  {Terminal.MarkupEncode(Path.GetFileName(scriptPath))}"));

        string workingDir = Path.GetDirectoryName(outputPath) ?? ".";
        var blenderHelperTask = BlenderHelper.RunScriptAsync(scriptPath, workingDir);
        bool ok = blenderHelperTask.GetAwaiter().GetResult();
        if (ok)
            t.AddRow(new Markup($"  [green]Re-texturing complete[/]"));
        else
            t.AddRow(new Markup($"  [red]Re-texturing failed[/]"));
    });
}

static void HandlePAAAnalyze(string path)
{
    var analysis = BIS.PAA.PaaAnalyzer.Analyze(path);

    Terminal.Card("paa analyze", t =>
    {
        t.AddRow(new Markup($"  [bold grey]Format:[/]    [deepskyblue2]{analysis.Format}[/]"));
        t.AddRow(new Markup($"  [bold grey]Size:[/]      {analysis.Width} × {analysis.Height}"));
        t.AddRow(new Markup($"  [bold grey]MIP maps:[/]  {analysis.MipmapCount}"));
        t.AddRow(new Markup($"  [bold grey]Alpha:[/]     {(analysis.HasAlpha ? "[green]yes[/]" : "[grey]no[/]")}"));
        t.AddRow(new Markup($"  [bold grey]Transparency:[/]  {(analysis.IsTransparent ? "[green]yes[/]" : "[grey]no[/]")}"));
        t.AddRow(new Markup($"  [bold grey]Category:[/]  {Terminal.MarkupEncode(analysis.CategoryLabel)}"));
    });
}

static void HandlePAASuggest(string path)
{
    var analysis = BIS.PAA.PaaAnalyzer.Analyze(path);
    var suggestion = BIS.PAA.PaaAnalyzer.SuggestOptimalFormat(analysis);

    Terminal.Card("paa suggest", t =>
    {
        t.AddRow(new Markup($"  [bold grey]Current:[/]  {analysis.Format}"));
        t.AddRow(new Markup($"  [bold grey]Optimal:[/] [green]{suggestion.RecommendedFormat}[/]"));
        t.AddRow(new Markup($"  [bold grey]Ratio:[/]    {suggestion.Rationale}"));
        t.AddRow(new Markup($"  [bold grey]Size:[/]     {suggestion.EstimatedSizeFactor:F3}× smaller"));
        if (!string.IsNullOrEmpty(suggestion.Notes))
        {
            t.AddRow(new Markup(""));
            t.AddRow(new Markup($"  [grey]{Terminal.MarkupEncode(suggestion.Notes)}[/]"));
        }
    });
}

static void HandlePBOList(string path, bool raw)
{
    var pbo = new BIS.PBO.PBO(path);

    Terminal.Card("pbo list", t =>
    {
        t.AddRow(new Markup($"  [bold grey]File:[/]     {Terminal.MarkupEncode(Path.GetFileName(path))}"));
        t.AddRow(new Markup($"  [bold grey]Entries:[/]  {pbo.Files.Count}"));

        if (raw)
        {
            long totalSize = 0;
            Terminal.Section("Contents (raw)");
            foreach (var entry in pbo.Files)
            {
                totalSize += entry.Size;
                var packInfo = entry.IsCompressed ? " [yellow](packed)[/]" : "";
                t.AddRow(new Table().Border(TableBorder.None).HideHeaders()
                    .AddColumn("")
                    .AddColumn("Name")
                    .AddColumn("Size")
                    .AddRow(new Markup("  "),
                        new Markup(Terminal.MarkupEncode(entry.FileName)),
                        new Markup($"[dim]{Terminal.FormatBytes(entry.Size),10}[/]{packInfo}")));
            }
            t.AddRow(new Markup(""));
            t.AddRow(new Markup($"  [bold]Total:[/]  {Terminal.FormatBytes(totalSize)}"));
            return;
        }

        var deobfuscator = new PboDeobfuscator();
        var result = deobfuscator.Process(pbo);

        var meta = new List<string>();
        if (result.IsObfuscated)
            meta.Add($"[yellow]deobfuscated ({result.MatchedProfile})[/]");
        if (result.FilteredOut.Count > 0)
            meta.Add($"[grey]{result.FilteredOut.Count} decoy hidden[/]");
        if (meta.Count > 0)
            t.AddRow(new Markup($"  [bold grey]Meta:[/]     {string.Join(", ", meta)}"));

        Terminal.Section("Contents");

        long totalSizeDeob = 0;
        var fileTable = new Table().Border(TableBorder.None).HideHeaders()
            .AddColumn("")
            .AddColumn("Name")
            .AddColumn("Size");
        for (int i = 0; i < pbo.Files.Count; i++)
        {
            if (result.FilteredOut.Contains(i))
                continue;

            var entry = pbo.Files[i];
            totalSizeDeob += entry.Size;

            bool recovered = result.RecoveredNames.TryGetValue(i, out var recoveredName);
            var packInfo = entry.IsCompressed ? "  [yellow]packed[/]" : "";

            if (recovered)
            {
                var originalName = entry.FileName;
                fileTable.AddRow(new Markup("  "),
                    new Markup($"{Terminal.MarkupEncode(recoveredName)} [green]✔[/]"),
                    new Markup($"[dim]{Terminal.FormatBytes(entry.Size),10}[/]{packInfo}"));
                if (originalName != recoveredName)
                    fileTable.AddRow(new Markup("    "),
                        new Markup($"[dim](was: {Terminal.MarkupEncode(originalName)})[/]"),
                        new Markup(""));
            }
            else
            {
                fileTable.AddRow(new Markup("  "),
                    new Markup(Terminal.MarkupEncode(entry.FileName)),
                    new Markup($"[dim]{Terminal.FormatBytes(entry.Size),10}[/]{packInfo}"));
            }
        }
        t.AddRow(fileTable);
        t.AddRow(new Markup(""));
        t.AddRow(new Markup($"  [bold]Total:[/]  {Terminal.FormatBytes(totalSizeDeob)}"));
    });
}

static void HandlePBOExtract(string path, DirectoryInfo? outputDir, bool raw, bool matchTextures, bool exportBlender, bool fuzzyMatch, FileInfo? retxFile = null, FileInfo? modelCfg = null, bool sidecars = true, bool keepBinarized = false)
{
    // Default: a folder next to the PBO with the same name (E:\mods\x.pbo -> E:\mods\x),
    // not a folder in the current working directory.
    var fullPath = Path.GetFullPath(path);
    var outDir = outputDir?.FullName ?? Path.Combine(
        Path.GetDirectoryName(fullPath) ?? ".",
        Path.GetFileNameWithoutExtension(fullPath));
    var pbo = new BIS.PBO.PBO(path);

    Terminal.Card("pbo extract", t =>
    {
        t.AddRow(new Markup($"  [bold grey]File:[/]    {Terminal.MarkupEncode(Path.GetFileName(path))}"));
        t.AddRow(new Markup($"  [bold grey]Output:[/]  {Terminal.MarkupEncode(outDir)}"));
    });

    if (raw)
    {
        Directory.CreateDirectory(outDir);
        pbo.ExtractFiles(pbo.Files, outDir);
        Terminal.Success($"Extracted {pbo.Files.Count} files to {outDir}");
        return;
    }

    var deobfuscator = new PboDeobfuscator();
    var result = deobfuscator.Process(pbo);

    Terminal.Section("Texture matching");

    // Apply pixel-content orphan matching BEFORE extraction so matched
    // names flow into the pathMap and reference updaters.
    if (matchTextures)
    {
        var applied = PaaContentMatcher.ApplyMatches(pbo, result);
        if (applied.Count > 0)
        {
            Terminal.Success($"Pixel-content matching: {applied.Count} orphan texture(s) auto-renamed");
            ShowAppliedTextureMatches(pbo, applied);
        }
        else
        {
            int orphanCount = CountOrphanPaas(pbo, result);
            Terminal.Warning($"No pixel-content matches for {orphanCount} orphan texture(s).");
        }
    }

    // Apply fuzzy structural PAA matching — after exact-match so orphans
    // that differ in color palette but share UV layout can still be matched.
    if (fuzzyMatch)
    {
        var fuzzyApplied = PaaContentMatcher.ApplyFuzzyMatches(pbo, result);
        if (fuzzyApplied.Count > 0)
        {
            Terminal.Success($"Fuzzy texture matching: {fuzzyApplied.Count} orphan texture(s) auto-renamed");
            ShowAppliedTextureMatches(pbo, fuzzyApplied);
        }
        else
        {
            int orphanCount = CountOrphanPaas(pbo, result);
            Terminal.Warning($"No fuzzy matches for {orphanCount} remaining orphan texture(s).");
        }
    }

    // Apply RVMAT content matching — after texture matching so known
    // texture names are available for reference inference.
    var rvmatApplied = RvmatContentMatcher.ApplyMatches(pbo, result);
    if (rvmatApplied.Count > 0)
        Terminal.Success($"RVMAT content matching: {rvmatApplied.Count} orphan material(s) auto-renamed");

    int extracted = DeobfuscatedExtract(pbo, result, outDir, out var pathMap, sidecars, keepBinarized);
    Terminal.SuccessCard("PBO Extract", $"Extracted {extracted} files to {outDir} (deobfuscated)");

    // ─── Blender export (PAA→PNG pre-conversion, then batch import via Blender) ───
    if (exportBlender)
    {
        Terminal.Section("Blender export");
        string blenderDir = Path.Combine(outDir, "_blender");
        var blenderTask = BlenderHelper.ExportAsync(outDir, blenderDir, modelCfg?.FullName);
        int blenderResult = blenderTask.GetAwaiter().GetResult();
        Terminal.Success($"Blender export complete: {Terminal.MarkupEncode(blenderDir)}");
    }

    if (retxFile != null)
    {
        Terminal.Section("Re-texture");
        string retxDir = Path.Combine(outDir, "_retx");
        Directory.CreateDirectory(retxDir);
        var p3dModels = Directory.GetFiles(outDir, "*.p3d", SearchOption.AllDirectories);
        if (p3dModels.Length == 0)
        {
            Terminal.Warning($"No .p3d files found in {outDir}");
        }
        else
        {
            Terminal.Info($"Batch re-texturing {p3dModels.Length} .p3d model(s)...");

            var modelPairs = new List<(string ModelPath, string OutputPath)>();
            foreach (var modelPath in p3dModels)
            {
                string relPath = Path.GetRelativePath(outDir, modelPath);
                string outputPath = Path.Combine(retxDir, relPath);
                Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                modelPairs.Add((modelPath, outputPath));
            }

            try
            {
                string scriptPath = RetextureExport.GenerateBatchRetextureScript(
                    modelPairs, retxFile.FullName);
                bool ok = BlenderHelper.RunScriptAsync(scriptPath, retxDir).GetAwaiter().GetResult();
                if (ok)
                    Terminal.Success($"Batch re-texture complete: {modelPairs.Count}/{modelPairs.Count} succeeded");
                else
                    Terminal.Error("Batch re-texture failed (some models may have failed)");
            }
            catch (Exception ex)
            {
                Terminal.Error($"Batch re-texture error: {ex.Message}");
            }
        }
    }
}

/// <summary>
/// Extracts PBO files applying deobfuscated names and updating internal
/// references (config.bin model= paths, P3D textures, RVMAT materials).
/// Decoy/stub entries are skipped entirely.
/// </summary>
static int DeobfuscatedExtract(BIS.PBO.PBO pbo, DeobfuscationResult result, string outDir, out Dictionary<string, string> pathMap, bool sidecars = true, bool keepBinarized = false)
{
    if (result.IsObfuscated)
        Terminal.Warning($"Detected: {result.MatchedProfile}");

    // Build path map: RawFileName (preserved obfuscated path) → output name
    // Recovered entries get their recovered names; non-recovered entries get
    // their sanitized names so reference updaters can resolve all paths.
    //
    // Output names must be unique. Obfuscated names often sanitize to the same
    // path (for example "data/ui/.paa" or "data/base/_co.paa"), and without
    // this step each entry overwrites the previous one on disk. Recovered
    // names get their slots first, so they keep their exact names.
    var finalNames = new Dictionary<int, string>();
    var uniqueNames = new UniqueEntryNames();
    for (int i = 0; i < pbo.Files.Count; i++)
    {
        if (result.FilteredOut.Contains(i)) continue;
        if (result.RecoveredNames.TryGetValue(i, out var recovered))
            finalNames[i] = uniqueNames.Allocate(recovered.Replace('\\', '/'));
    }
    for (int i = 0; i < pbo.Files.Count; i++)
    {
        if (result.FilteredOut.Contains(i)) continue;
        if (!finalNames.ContainsKey(i))
            finalNames[i] = uniqueNames.Allocate(pbo.Files[i].FileName.Replace('\\', '/'));
    }

    pathMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var kvp in result.RecoveredNames)
    {
        var orig = pbo.Files[kvp.Key].RawFileName.Replace('\\', '/');
        pathMap[orig] = finalNames.TryGetValue(kvp.Key, out var unique)
            ? unique
            : kvp.Value.Replace('\\', '/');
    }
    foreach (var (i, final) in finalNames)
    {
        if (result.RecoveredNames.ContainsKey(i)) continue;
        var orig = pbo.Files[i].RawFileName.Replace('\\', '/');
        if (!pathMap.ContainsKey(orig))
            pathMap[orig] = final;
    }

    // Run reference updaters on each entry
    // When debinarizing (!keepBinarized), P3D references are updated in-place
    // right before ODOL->MLOD conversion to avoid redundant ODOL re-serialization.
    var p3dUpdater = new P3DTextureReferenceUpdater(pbo.Prefix);
    var modifiedData = new Dictionary<int, byte[]>();
    var updaters = new List<IReferenceUpdater>();
    if (keepBinarized)
        updaters.Add(p3dUpdater);
    updaters.Add(new RVMATReferenceUpdater(pbo.Prefix));
    updaters.Add(new ConfigReferenceUpdater(pbo.Prefix));

    for (int i = 0; i < pbo.Files.Count; i++)
    {
        if (result.FilteredOut.Contains(i)) continue;
        foreach (var updater in updaters)
        {
            if (modifiedData.ContainsKey(i)) break;
            var data = updater.UpdateReferences(pbo.Files[i], pathMap);
            if (data != null)
            {
                modifiedData[i] = data;
                break;
            }
        }
    }

    int extracted = 0;
    var dirModelCfgs = new Dictionary<string, ModelCfgBuilder>(StringComparer.OrdinalIgnoreCase);
    var pendingRvmats = new Dictionary<string, BIS.P3D.ODOL.EmbeddedMaterial>(StringComparer.OrdinalIgnoreCase);
    var pendingRtms = new List<(string Path, byte[] RawBytes)>();
    var pboSkeletons = new List<SkeletonDefinition>();
    var seenSkeletonNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    Directory.CreateDirectory(outDir);
    for (int i = 0; i < pbo.Files.Count; i++)
    {
        if (result.FilteredOut.Contains(i)) continue;
        var entry = pbo.Files[i];
        string entryName = finalNames[i].ToLowerInvariant();

        // Detect files that need format conversion for pack-ready output
        bool isTexHeaders = entryName.Equals("texheaders.bin", StringComparison.OrdinalIgnoreCase);
        if (isTexHeaders && !modifiedData.ContainsKey(i))
        {
            // texHeaders.bin is a generated cache — HEMTT regenerates it from .paa files.
            continue;
        }

        bool isConfigBin = !keepBinarized && (entryName.Equals("config.bin", StringComparison.OrdinalIgnoreCase)
            || entryName.EndsWith("/config.bin", StringComparison.OrdinalIgnoreCase));
        bool isRapTextCandidate = !keepBinarized && (
               entryName.EndsWith(".rvmat", StringComparison.OrdinalIgnoreCase)
            || entryName.EndsWith(".bisurf", StringComparison.OrdinalIgnoreCase)
            || entryName.EndsWith(".bikb", StringComparison.OrdinalIgnoreCase)
            || entryName.EndsWith(".sqm", StringComparison.OrdinalIgnoreCase)
            || entryName.EndsWith(".fsm", StringComparison.OrdinalIgnoreCase)
            || entryName.EndsWith(".ext", StringComparison.OrdinalIgnoreCase)
            || entryName.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase)
            || entryName.EndsWith(".hpp", StringComparison.OrdinalIgnoreCase)
            || entryName.EndsWith(".cpp", StringComparison.OrdinalIgnoreCase)
            || entryName.EndsWith(".biproj", StringComparison.OrdinalIgnoreCase));
        bool isP3D = !keepBinarized && entryName.EndsWith(".p3d", StringComparison.OrdinalIgnoreCase);
        bool isRTM = !keepBinarized && entryName.EndsWith(".rtm", StringComparison.OrdinalIgnoreCase);
        bool isWRP = !keepBinarized && entryName.EndsWith(".wrp", StringComparison.OrdinalIgnoreCase);
        bool isModelCfg = entryName.EndsWith("model.cfg", StringComparison.OrdinalIgnoreCase);

        // Rename files that get converted
        string outputName = entryName;
        if (isConfigBin) outputName = entryName[..^4] + ".cpp";
        // .p3d keeps its extension — game reads both ODOL and MLOD formats

        var path = Path.Combine(outDir, outputName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        if (isConfigBin || isRapTextCandidate || isP3D || isRTM || isWRP || isModelCfg)
        {
            byte[] rawBytes;
            if (modifiedData.TryGetValue(i, out var mod))
            {
                rawBytes = mod;
            }
            else
            {
                using var src = entry.OpenRead();
                using var ms = new MemoryStream();
                src.CopyTo(ms);
                rawBytes = ms.ToArray();
            }

            if (isConfigBin || isRapTextCandidate)
            {
                if (IsRapBinary(rawBytes))
                    File.WriteAllText(path, DerapifyConfig(rawBytes));
                else
                    File.WriteAllBytes(path, rawBytes);
            }
            else if (isModelCfg)
            {
                File.WriteAllBytes(path, rawBytes);
                try
                {
                    foreach (var sk in SkeletonDefinition.ParseModelCfg(System.Text.Encoding.UTF8.GetString(rawBytes)))
                    {
                        if (seenSkeletonNames.Add(sk.Name))
                            pboSkeletons.Add(sk);
                    }
                }
                catch { }
            }
            else if (isRTM)
            {
                pendingRtms.Add((path, rawBytes));
            }
            else if (isWRP)
            {
                if (BIS.WRP.OPRW.IsOPRW(rawBytes))
                {
                    try
                    {
                        using var ms = new MemoryStream(rawBytes);
                        var oprw = new BIS.WRP.OPRW(ms);
                        var editable = oprw.ToEditableWrp();
                        using (var fs = File.Create(path))
                        using (var bw = new BinaryWriterEx(fs))
                            editable.Write(bw);
                        if (sidecars && !File.Exists(path + ".cfg"))
                            File.WriteAllText(path + ".cfg", BIS.WRP.Conversion.WrpSidecarExtractor.SerializeSidecar(oprw), new System.Text.UTF8Encoding(false));
                    }
                    catch (Exception ex)
                    {
                        Terminal.Warning($"Failed to debinarize WRP '{outputName}': {ex.Message} (wrote original bytes)");
                        File.WriteAllBytes(path, rawBytes);
                    }
                }
                else
                {
                    File.WriteAllBytes(path, rawBytes);
                }
            }
            else
            {
                var mlodBytes = TryConvertP3DToMLOD(rawBytes, outputName, p3dUpdater, pathMap, out var odol);
                File.WriteAllBytes(path, mlodBytes ?? rawBytes);

                if (odol != null)
                {
                    var skel = odol.ModelInfo?.Skeleton;
                    if (skel != null && !string.IsNullOrEmpty(skel.SkeletonName)
                        && skel.SkeletonBoneNames is { Length: > 0 }
                        && seenSkeletonNames.Add(skel.SkeletonName))
                    {
                        pboSkeletons.Add(new SkeletonDefinition(
                            skel.SkeletonName,
                            skel.SkeletonBoneNames.Select(b => (b.BoneName, b.ParentBoneName)).ToList()));
                    }

                    if (sidecars)
                    {
                        var p3dDir = Path.GetDirectoryName(path) ?? outDir;
                        if (!dirModelCfgs.TryGetValue(p3dDir, out var builder))
                        {
                            builder = new ModelCfgBuilder();
                            dirModelCfgs[p3dDir] = builder;
                        }
                        builder.Add(path, odol);

                        foreach (var (matPath, mat) in RvmatExtractor.CollectMaterials(odol))
                            pendingRvmats.TryAdd(matPath, mat);
                    }
                }
            }
        }
        else if (modifiedData.TryGetValue(i, out var data))
        {
            File.WriteAllBytes(path, data);
        }
        else
        {
            using var source = entry.OpenRead();
            using var target = File.Create(path);
            source.CopyTo(target);
        }

        extracted++;
    }

    foreach (var (rtmPath, rawBytes) in pendingRtms)
    {
        if (RTMB.IsBMTR(rawBytes))
        {
            try
            {
                using var ms = new MemoryStream(rawBytes);
                var rtmb = new RTMB(ms);
                var skel = SkeletonDefinition.SelectBest(rtmb.BoneNames, pboSkeletons);
                var rtm = RtmDebinarizer.Convert(rtmb, skel);
                rtm.WriteToFile(rtmPath);
                if (sidecars && !File.Exists(rtmPath + ".cfg"))
                    File.WriteAllText(rtmPath + ".cfg", RtmDebinarizer.SerializeSidecar(rtmb, skel?.Name));
                continue;
            }
            catch (Exception ex)
            {
                Terminal.Warning($"Failed to debinarize RTM '{Path.GetRelativePath(outDir, rtmPath)}': {ex.Message} (wrote original bytes)");
            }
        }
        File.WriteAllBytes(rtmPath, rawBytes);
    }

    if (sidecars && !keepBinarized)
    {
        foreach (var (dir, builder) in dirModelCfgs)
        {
            if (builder.IsEmpty) continue;
            var cfgPath = Path.Combine(dir, "model.cfg");
            if (!File.Exists(cfgPath))
                File.WriteAllText(cfgPath, builder.ToConfigText());
        }

        foreach (var (matPath, mat) in pendingRvmats)
        {
            if (IsExternalEngineDataPath(matPath, pbo.Prefix)) continue;
            var target = SafeCombine(outDir, matPath.ToLowerInvariant(), pbo.Prefix);
            if (target == null || File.Exists(target)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, RvmatExtractor.Serialize(mat));
        }
    }

    if (result.FilteredOut.Count > 0)
        Terminal.Muted($"({result.FilteredOut.Count} decoy/stub entries skipped)");

    return extracted;
}

static int CountOrphanPaas(BIS.PBO.PBO pbo, DeobfuscationResult result)
{
    int count = 0;
    for (int i = 0; i < pbo.Files.Count; i++)
    {
        if (result.FilteredOut.Contains(i)) continue;
        if (result.RecoveredNames.ContainsKey(i)) continue;
        if (pbo.Files[i].FileName.EndsWith(".paa", StringComparison.OrdinalIgnoreCase))
            count++;
    }
    return count;
}

static void ShowAppliedTextureMatches(BIS.PBO.PBO pbo, Dictionary<int, string> applied)
{
    Terminal.Table(["Orphan", "Auto-Renamed To"],
        applied.Select(kvp => new[]
        {
            $"[grey]{Terminal.MarkupEncode(pbo.Files[kvp.Key].FileName)}[/]",
            $"[green]{Terminal.MarkupEncode(kvp.Value)}[/]"
        }));
}

static string DerapifyConfig(byte[] configBinData)
{
    using var ms = new MemoryStream(configBinData);
    var config = new ParamFile(ms);
    var text = ConfigSerializer.SerializeToArmaText(config);
    return NormalizeConfigPaths(text);
}

/// <summary>
/// Normalizes file path strings in generated config/material text to lowercase
/// so they match extracted lowercase paths while preserving existing separators (\ or /).
/// </summary>
static string NormalizeConfigPaths(string configText)
{
    var pathExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".paa", ".p3d", ".rvmat", ".rtm", ".bisurf", ".bikb",
        ".wss", ".ogg", ".sqf", ".sqs", ".fsm", ".sqm", ".hpp", ".bin"
    };

    return System.Text.RegularExpressions.Regex.Replace(
        configText,
        "\"([^\"\\r\\n]+)\"",
        m =>
        {
            var inner = m.Groups[1].Value;
            if (inner.IndexOfAny(['"', ' ', ';']) >= 0) return m.Value;
            var ext = Path.GetExtension(inner);
            if (!string.IsNullOrEmpty(ext) && pathExtensions.Contains(ext))
                return "\"" + inner.ToLowerInvariant() + "\"";
            return m.Value;
        });
}

static bool IsRapBinary(ReadOnlySpan<byte> data) =>
    data.Length >= 4 && data[0] == 0 && data[1] == (byte)'r' && data[2] == (byte)'a' && data[3] == (byte)'P';

static bool IsSyntheticMaterial(string bisPath)
{
    if (string.IsNullOrWhiteSpace(bisPath) || bisPath.StartsWith('#')) return true;
    var normalized = bisPath.TrimStart('/', '\\').Replace('\\', '/');
    return normalized.Equals("a3/data_f/default.rvmat", StringComparison.OrdinalIgnoreCase)
        || normalized.Equals("ca/data/default.rvmat", StringComparison.OrdinalIgnoreCase);
}

static bool IsExternalEngineDataPath(string bisPath, string? pboPrefix)
{
    if (IsSyntheticMaterial(bisPath)) return true;
    var normalized = bisPath.TrimStart('/', '\\').Replace('\\', '/');
    if (!string.IsNullOrEmpty(pboPrefix))
    {
        var normPrefix = pboPrefix.Trim('/', '\\').Replace('\\', '/');
        if (!string.IsNullOrEmpty(normPrefix) && normalized.StartsWith(normPrefix + "/", StringComparison.OrdinalIgnoreCase))
            return false;
    }
    return normalized.StartsWith("a3/", StringComparison.OrdinalIgnoreCase)
        || normalized.StartsWith("ca/", StringComparison.OrdinalIgnoreCase);
}

static string? SafeCombine(string rootDir, string bisRelPath, string? stripPrefix = null)
{
    var rel = bisRelPath.TrimStart('/', '\\').Replace('\\', '/');
    if (!string.IsNullOrEmpty(stripPrefix))
    {
        var normPrefix = stripPrefix.Trim('/', '\\').Replace('\\', '/');
        if (!string.IsNullOrEmpty(normPrefix) && rel.StartsWith(normPrefix + "/", StringComparison.OrdinalIgnoreCase))
            rel = rel[(normPrefix.Length + 1)..];
    }

    if (string.IsNullOrWhiteSpace(rel) || rel.IndexOfAny(['?', '*', '<', '>', '|', '"']) >= 0) return null;

    var fullRoot = Path.GetFullPath(rootDir);
    if (!fullRoot.EndsWith(Path.DirectorySeparatorChar))
        fullRoot += Path.DirectorySeparatorChar;

    var combined = Path.GetFullPath(Path.Combine(fullRoot, rel.Replace('/', Path.DirectorySeparatorChar)));
    return combined.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase) ? combined : null;
}

static byte[]? TryConvertP3DToMLOD(
    byte[] p3dData,
    string displayPath,
    P3DTextureReferenceUpdater p3dUpdater,
    Dictionary<string, string> pathMap,
    out BIS.P3D.ODOL.ODOL? odol)
{
    odol = null;
    try
    {
        using var ms = new MemoryStream(p3dData);
        var p3d = new P3D(ms);
        bool modified = p3dUpdater.UpdateReferencesInPlace(p3d, pathMap);
        if (p3d.IsODOLFormat && p3d.ODOL != null)
        {
            odol = p3d.ODOL;
            var mlod = ODOL2MLOD.Convert(p3d.ODOL);
            using var outMs = new MemoryStream();
            mlod.WriteToStream(outMs);
            return outMs.ToArray();
        }
        if (p3d.IsMLODFormat && p3d.MLOD != null && modified)
        {
            using var outMs = new MemoryStream();
            p3d.MLOD.WriteToStream(outMs);
            return outMs.ToArray();
        }
    }
    catch (Exception ex)
    {
        odol = null;
        Terminal.Warning($"Failed to debinarize P3D '{displayPath}': {ex.Message} (wrote original bytes)");
    }
    return null;
}

static void HandlePBOPack(string sourceDir, FileInfo? output, string? prefix, bool compress)
{
    var dir = new DirectoryInfo(sourceDir);
    var outPath = output?.FullName ?? dir.FullName.TrimEnd('/', '\\') + ".pbo";
    var prefixVal = prefix ?? dir.Name;

    var pbo = new PBO();
    pbo.PropertiesPairs.Add(new KeyValuePair<string, string>("prefix", prefixVal));

    var files = dir.GetFiles("*", SearchOption.AllDirectories);
    foreach (var file in files)
    {
        var relativePath = Path.GetRelativePath(sourceDir, file.FullName).Replace('\\', '/');
        pbo.Files.Add(new PBOFileToAdd(file, relativePath));
    }

    pbo.SaveTo(outPath, compress);

    Terminal.Card("pbo pack", t =>
    {
        var compressInfo = compress ? " (compressed)" : "";
        t.AddRow(new Markup($"  [bold grey]Files:[/]    {files.Length}{compressInfo}"));
        t.AddRow(new Markup($"  [bold grey]Prefix:[/]   [deepskyblue2]{Terminal.MarkupEncode(prefixVal)}[/]"));
        t.AddRow(new Markup($"  [bold grey]Output:[/]   [green]{Terminal.MarkupEncode(outPath)}[/]"));

        // Validate the generated PBO
        try
        {
            var linter = new PboLinter();
            var linterDiags = linter.Lint(pbo);
            if (linterDiags.Count > 0)
            {
                t.AddRow(new Markup(""));
                t.AddRow(new Markup($"  [orange1]Validation issues:[/]"));
                foreach (var d in linterDiags)
                    t.AddRow(new Markup($"    [orange1]{Terminal.MarkupEncode(d.ToString())}[/]"));
            }
            else
            {
                t.AddRow(new Markup(""));
                t.AddRow(new Markup($"  [green]✔ No validation issues[/]"));
            }
        }
        catch (Exception ex)
        {
            t.AddRow(new Markup($"  [red]Validation error: {Terminal.MarkupEncode(ex.Message)}[/]"));
        }
    });
}

static int HandleFmtSqf(string path, bool check)
{
    var files = DiscoverFiles(path, "*.sqf");
    if (files.Length == 0) return 1;

    var formatter = new SqfFormatter();
    var anyChanged = false;
    var totalChanged = 0;
    var sw = System.Diagnostics.Stopwatch.StartNew();

    void ProcessOne(string file)
    {
        var source = File.ReadAllText(file);
        var formatted = formatter.Format(source);

        if (formatted != source)
        {
            anyChanged = true;
            totalChanged++;
            if (check)
            {
                Terminal.Warning($"{Terminal.MarkupEncode(file)}: would reformat");
            }
            else
            {
                File.WriteAllText(file, formatted);
            }
        }
    }

    if (files.Length > 1)
        Terminal.Progress($"Formatting {files.Length} SQF files...", files.Length, task =>
        {
            foreach (var file in files)
            {
                ProcessOne(file);
                task.Increment(1);
            }
        });
    else
        foreach (var file in files) ProcessOne(file);
    sw.Stop();

    var duration = $"{sw.ElapsedMilliseconds / 1000.0:F1}s";
    if (check)
    {
        if (anyChanged)
            Terminal.ErrorCard("SQF Format (check)", $"{files.Length} file(s) checked, {totalChanged} would reformat in {duration}");
        else
            Terminal.SuccessCard("SQF Format (check)", $"{files.Length} file(s) checked, all files are clean in {duration}");
    }
    else
    {
        if (anyChanged)
            Terminal.SuccessCard("SQF Format", $"{files.Length} file(s) processed, {totalChanged} reformatted in {duration}");
        else
            Terminal.SuccessCard("SQF Format", $"{files.Length} file(s) processed, all clean in {duration}");
    }
    return anyChanged ? 1 : 0;
}

static void HandleConfigInfo(string path)
{
    var bytes = File.ReadAllBytes(path);
    bool isRap = IsRapBinary(bytes);
    ParamFile config;
    if (isRap)
    {
        using var ms = new MemoryStream(bytes);
        config = new ParamFile(ms);
    }
    else
    {
        config = new ConfigParser().ParseFile(path);
    }

    int classes = 0, values = 0, arrays = 0, externs = 0, deletes = 0;
    void CountEntries(ParamClass cls)
    {
        foreach (var e in cls.Entries)
        {
            switch (e)
            {
                case ParamClass sub:
                    classes++;
                    CountEntries(sub);
                    break;
                case ParamValue:
                    values++;
                    break;
                case ParamArray:
                case ParamArraySpec:
                    arrays++;
                    break;
                case ParamExternClass:
                    externs++;
                    break;
                case ParamDeleteClass:
                    deletes++;
                    break;
            }
        }
    }
    if (config.Root != null) CountEntries(config.Root);

    Terminal.Card("config info", t =>
    {
        t.AddRow(new Markup($"  [bold grey]File:[/]     {Terminal.MarkupEncode(Path.GetFileName(path))}"));
        t.AddRow(new Markup($"  [bold grey]Format:[/]   {(isRap ? "raP (binarized)" : "Text")}"));
        t.AddRow(new Markup($"  [bold grey]Classes:[/]  {classes}"));
        t.AddRow(new Markup($"  [bold grey]Values:[/]   {values}"));
        t.AddRow(new Markup($"  [bold grey]Arrays:[/]   {arrays}"));
        if (externs > 0) t.AddRow(new Markup($"  [bold grey]Externs:[/]  {externs}"));
        if (deletes > 0) t.AddRow(new Markup($"  [bold grey]Deletes:[/]  {deletes}"));
    });
}

static void HandleConfigConvert(string path, FileInfo? output)
{
    var bytes = File.ReadAllBytes(path);
    bool isRap = IsRapBinary(bytes);
    string text;
    if (isRap)
    {
        text = DerapifyConfig(bytes);
    }
    else
    {
        var config = new ConfigParser().ParseFile(path);
        text = ConfigSerializer.SerializeToArmaText(config);
    }

    string outPath;
    if (output != null)
    {
        outPath = output.FullName;
    }
    else if (path.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
    {
        outPath = Path.ChangeExtension(path, ".cpp");
    }
    else
    {
        var dir = Path.GetDirectoryName(path) ?? ".";
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        outPath = Path.Combine(dir, $"{stem}.debin{ext}");
    }

    var outDir = Path.GetDirectoryName(outPath);
    if (!string.IsNullOrEmpty(outDir))
        Directory.CreateDirectory(outDir);
    File.WriteAllText(outPath, text, new System.Text.UTF8Encoding(false));

    Terminal.Card("config convert", t =>
    {
        t.AddRow(new Markup($"  [bold grey]Source:[/]  {Terminal.MarkupEncode(path)} ({(isRap ? "raP" : "Text")})"));
        t.AddRow(new Markup($"  [bold grey]Output:[/]  [green]{Terminal.MarkupEncode(outPath)}[/]"));
    });
}

static void HandleConfigSerialize(string path, FileInfo output)
{
    var parser = new ConfigParser();
    var config = parser.ParseFile(path);
    using var stream = File.Create(output.FullName);
    ConfigSerializer.Serialize(config, stream);

    Terminal.Card("config serialize", t =>
    {
        t.AddRow(new Markup($"  [bold grey]Source:[/]  {Terminal.MarkupEncode(path)}"));
        t.AddRow(new Markup($"  [bold grey]Output:[/] [green]{Terminal.MarkupEncode(output.FullName)}[/]"));
    });
}

// ─── New format handlers (wrp/rtm/pak/ebo/alb) ───

static void HandleWRPInfo(string path)
{
    var wrp = new AnyWrp();
    using (var fs = File.OpenRead(path))
        wrp.Read(new BinaryReaderEx(fs));

    Terminal.Card("wrp info", t =>
    {
        t.AddRow(new Markup($"  [bold grey]File:[/]         {Terminal.MarkupEncode(Path.GetFileName(path))}"));
        t.AddRow(new Markup($"  [bold grey]Format:[/]       {(wrp.Binarized != null ? $"OPRW v{wrp.Binarized.Version} (binarized)" : "8WVR (editable)")}"));
        if (wrp.Binarized != null && wrp.Binarized.AppID != 0)
            t.AddRow(new Markup($"  [bold grey]AppID:[/]        {wrp.Binarized.AppID}"));
        t.AddRow(new Markup($"  [bold grey]LandRange:[/]    {wrp.LandRangeX} × {wrp.LandRangeY}"));
        t.AddRow(new Markup($"  [bold grey]TerrainRange:[/] {wrp.TerrainRangeX} × {wrp.TerrainRangeY}"));
        t.AddRow(new Markup($"  [bold grey]CellSize:[/]     {wrp.CellSize}"));
        t.AddRow(new Markup($"  [bold grey]MatNames:[/]     {wrp.MatNames.Length}"));
        t.AddRow(new Markup($"  [bold grey]Objects:[/]      {Terminal.FormatCount(wrp.ObjectsCount)}"));
        if (wrp.Binarized != null)
        {
            t.AddRow(new Markup($"  [bold grey]Peaks:[/]        {Terminal.FormatCount(wrp.Binarized.Mountains?.Length ?? 0)}"));
            t.AddRow(new Markup($"  [bold grey]Entities:[/]     {Terminal.FormatCount(wrp.Binarized.EntityInfos?.Length ?? 0)}"));
        }
    });
}

static void HandleWRPConvert(string path, FileInfo? output, bool sidecars)
{
    var wrp = new AnyWrp();
    using (var fs = File.OpenRead(path))
        wrp.Read(new BinaryReaderEx(fs));

    var editable = wrp.GetEditableWrp();
    string outPath = output?.FullName ?? Path.Combine(
        Path.GetDirectoryName(path) ?? ".",
        Path.GetFileNameWithoutExtension(path) + ".debin.wrp");

    var outDir = Path.GetDirectoryName(outPath);
    if (!string.IsNullOrEmpty(outDir))
        Directory.CreateDirectory(outDir);

    using (var outFs = File.Create(outPath))
    using (var bw = new BinaryWriterEx(outFs))
        editable.Write(bw);

    string? sidecarPath = null;
    if (sidecars && wrp.Binarized != null)
    {
        sidecarPath = outPath + ".cfg";
        File.WriteAllText(sidecarPath, BIS.WRP.Conversion.WrpSidecarExtractor.SerializeSidecar(wrp.Binarized), new System.Text.UTF8Encoding(false));
    }

    Terminal.Card("wrp convert", t =>
    {
        t.AddRow(new Markup($"  [bold grey]8WVR Output:[/]  [green]{Terminal.MarkupEncode(outPath)}[/]"));
        t.AddRow(new Markup($"  [bold grey]Terrain:[/]      {editable.TerrainRangeX} × {editable.TerrainRangeY} (cell {editable.CellSize})"));
        t.AddRow(new Markup($"  [bold grey]Materials:[/]    {editable.MatNames.Length}"));
        t.AddRow(new Markup($"  [bold grey]Objects:[/]      {Terminal.FormatCount(editable.ObjectsCount)}"));
        if (sidecarPath != null)
            t.AddRow(new Markup($"  [bold grey].wrp.cfg:[/]     [green]{Terminal.MarkupEncode(sidecarPath)}[/]"));
    });
}

static void HandleRTMInfo(string path)
{
    var header = new byte[4];
    using (var fs = File.OpenRead(path))
        _ = fs.Read(header, 0, 4);

    if (RTMB.IsBMTR(header))
    {
        var rtmb = new RTMB(path);
        var duration = rtmb.PhaseTimes.Length > 0 ? rtmb.PhaseTimes[^1] : 0f;

        Terminal.Card("rtm info", t =>
        {
            t.AddRow(new Markup($"  [bold grey]File:[/]         {Terminal.MarkupEncode(Path.GetFileName(path))}"));
            t.AddRow(new Markup($"  [bold grey]Format:[/]       [deepskyblue2]BMTR v{rtmb.Version}[/]"));
            t.AddRow(new Markup($"  [bold grey]Bones:[/]        {rtmb.BoneNames.Length}"));
            t.AddRow(new Markup($"  [bold grey]Phases:[/]       {rtmb.Phases.Length}"));
            t.AddRow(new Markup($"  [bold grey]Duration:[/]     {duration:F3}s"));
            t.AddRow(new Markup($"  [bold grey]Reversed:[/]     {rtmb.Reversed}"));
            t.AddRow(new Markup($"  [bold grey]PreloadCount:[/] {rtmb.PreloadCount}"));
            t.AddRow(new Markup($"  [bold grey]Step:[/]         X:{rtmb.Step.X:F3} Y:{rtmb.Step.Y:F3} Z:{rtmb.Step.Z:F3}"));
            if (rtmb.MetaDataValues?.Length > 0)
                t.AddRow(new Markup($"  [bold grey]MetaData:[/]     {Terminal.MarkupEncode(string.Join(", ", rtmb.MetaDataValues))}"));
            if (rtmb.AnimKeyStones?.Length > 0)
                t.AddRow(new Markup($"  [bold grey]Keystones:[/]    {rtmb.AnimKeyStones.Length}"));
        });
        return;
    }

    var rtm = new RTM(path);
    var rtmDuration = rtm.FrameTimes.Length > 0 ? rtm.FrameTimes[^1] : 0f;

    Terminal.Card("rtm info", t =>
    {
        t.AddRow(new Markup($"  [bold grey]File:[/]         {Terminal.MarkupEncode(Path.GetFileName(path))}"));
        t.AddRow(new Markup($"  [bold grey]Format:[/]       [green]{(rtm.MetaData.Count > 0 || rtm.Keystones.Count > 0 ? "RTM_MDAT + RTM_0101" : "RTM_0101")}[/]"));
        t.AddRow(new Markup($"  [bold grey]Bones:[/]        {rtm.BoneNames.Length}"));
        t.AddRow(new Markup($"  [bold grey]Frames:[/]       {rtm.FrameTimes.Length}"));
        t.AddRow(new Markup($"  [bold grey]Duration:[/]     {rtmDuration:F3}s"));
        t.AddRow(new Markup($"  [bold grey]Displacement:[/] X:{rtm.Displacement.X:F3} Y:{rtm.Displacement.Y:F3} Z:{rtm.Displacement.Z:F3}"));
        if (rtm.MetaData.Count > 0)
            t.AddRow(new Markup($"  [bold grey]MetaData:[/]     {Terminal.MarkupEncode(string.Join(", ", rtm.MetaData.Select(kv => $"{kv.Key}={kv.Value}")))}"));
        if (rtm.Keystones.Count > 0)
            t.AddRow(new Markup($"  [bold grey]Keystones:[/]    {rtm.Keystones.Count}"));
    });
}

static void HandleRTMConvert(string path, FileInfo? output, FileInfo? modelCfg, FileInfo? pivotsFile, bool sidecars)
{
    var rtmb = new RTMB(path);
    var candidates = new List<SkeletonDefinition>();
    if (modelCfg != null)
        candidates.AddRange(SkeletonDefinition.ParseModelCfg(File.ReadAllText(modelCfg.FullName)));
    else
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        var autoCfg = Path.Combine(dir, "model.cfg");
        if (File.Exists(autoCfg))
            candidates.AddRange(SkeletonDefinition.ParseModelCfg(File.ReadAllText(autoCfg)));
    }

    var skel = SkeletonDefinition.SelectBest(rtmb.BoneNames, candidates);
    if (skel != null && pivotsFile != null)
    {
        using var fs = File.OpenRead(pivotsFile.FullName);
        var p3d = new BIS.P3D.P3D(fs);
        if (p3d.ODOL != null)
        {
            var memLod = p3d.ODOL.Lods?.FirstOrDefault(l => System.Math.Abs(l.Resolution - 1e15f) < 1e13f);
            if (memLod?.NamedSelections != null && memLod.Vertices != null)
            {
                var bc = p3d.ODOL.ModelInfo.BoundingCenter;
                var map = new Dictionary<string, BIS.Core.Math.Vector3P>(StringComparer.OrdinalIgnoreCase);
                foreach (var sel in memLod.NamedSelections)
                {
                    if (sel?.SelectedVertices == null || sel.SelectedVertices.Count == 0) continue;
                    var v = memLod.Vertices[sel.SelectedVertices[0]];
                    map[sel.Name] = new BIS.Core.Math.Vector3P(v.X + bc.X, v.Y + bc.Y, v.Z + bc.Z);
                }
                skel = skel.WithPivots(map);
            }
        }
    }

    var outPath = output?.FullName ?? Path.ChangeExtension(path, ".debin.rtm");
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)) ?? ".");

    var rtm = RtmDebinarizer.Convert(rtmb, skel);
    rtm.WriteToFile(outPath);

    Terminal.Card("rtm convert", t =>
    {
        t.AddRow(new Markup($"  BMTR → RTM:   [green]{Terminal.MarkupEncode(outPath)}[/]"));
        t.AddRow(new Markup($"  Skeleton:     {(skel != null ? Terminal.MarkupEncode(skel.Name) : "[grey](flat/none)[/]")}"));
        t.AddRow(new Markup($"  Frames/Bones: {rtm.FrameTimes.Length} / {rtm.BoneNames.Length}"));
        if (sidecars)
        {
            var cfgPath = outPath + ".cfg";
            File.WriteAllText(cfgPath, RtmDebinarizer.SerializeSidecar(rtmb, skel?.Name));
            t.AddRow(new Markup($"  .rtm.cfg:     [green]{Terminal.MarkupEncode(cfgPath)}[/]"));
        }
    });
}

static void HandlePAKList(string path)
{
    using var pak = PakFile.Open(path);

    Terminal.Card("pak list", t =>
    {
        t.AddRow(new Markup($"  [bold grey]File:[/]     {Terminal.MarkupEncode(Path.GetFileName(path))}"));
        t.AddRow(new Markup($"  [bold grey]Version:[/]  {pak.Version}"));
        t.AddRow(new Markup($"  [bold grey]FileSize:[/] {Terminal.FormatBytes(pak.FileSize)}"));

        var entries = pak.Entries.Where(e => !e.IsDirectory).ToList();
        var dirs = pak.Entries.Where(e => e.IsDirectory).ToList();
        t.AddRow(new Markup($"  [bold grey]Entries:[/]  {entries.Count} files, {dirs.Count} directories"));

        t.AddRow(new Markup(""));
        Terminal.Section("Contents");
        t.AddRow(new Markup(""));
        var fileTable = new Table().Border(TableBorder.None).HideHeaders()
            .AddColumn("")
            .AddColumn("Name")
            .AddColumn("Size")
            .AddColumn("Compressed")
            .AddColumn("Type");
        foreach (var entry in entries)
        {
            fileTable.AddRow(
                new Markup("  "),
                new Markup(Terminal.MarkupEncode(entry.FullPath)),
                new Markup(Terminal.FormatBytes(entry.OriginalSize)),
                new Markup(Terminal.FormatBytes(entry.CompressedSize)),
                new Markup(entry.CompressionType == PakCompressionType.Zlib ? "zlib" : "none"));
        }
        t.AddRow(fileTable);
    });
}

static void HandleEBOInfo(string path, string? rc4Key)
{
    EBO ebo;
    bool keyProvided = rc4Key != null;
    if (rc4Key != null)
    {
        var keyBytes = Convert.FromHexString(rc4Key);
        ebo = new EBO(path, keyBytes);
    }
    else
    {
        ebo = new EBO(path);
    }

    Terminal.Card("ebo info", t =>
    {
        t.AddRow(new Markup($"  [bold grey]File:[/]      {Terminal.MarkupEncode(Path.GetFileName(path))}"));
        t.AddRow(new Markup($"  [bold grey]Entries:[/]   {ebo.Files.Count}"));
        t.AddRow(new Markup($"  [bold grey]Encrypted:[/] {(keyProvided ? "[green]yes[/]" : "[yellow]yes (no key)[/]")}"));
        t.AddRow(new Markup($"  [bold grey]RC4 key:[/]   {(keyProvided ? "[green]provided[/]" : "[grey]none[/]")}"));
    });
}

static void HandleALBInfo(string path)
{
    var alb = new ALB1(new BinaryReaderEx(File.OpenRead(path)));

    Terminal.Card("alb info", t =>
    {
        t.AddRow(new Markup($"  [bold grey]File:[/]    {Terminal.MarkupEncode(Path.GetFileName(path))}"));
        t.AddRow(new Markup($"  [bold grey]Tags:[/]    {alb.TagsCount}"));
        t.AddRow(new Markup($"  [bold grey]Classes:[/] {alb.ClassesCount}"));
        t.AddRow(new Markup($"  [bold grey]Entries:[/] {alb.EntriesCount}"));
    });
}

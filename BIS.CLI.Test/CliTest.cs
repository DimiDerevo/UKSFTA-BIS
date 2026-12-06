using System.Diagnostics;
using Xunit;

namespace BIS.CLI.Test;

public class CliTest : IDisposable
{
    private readonly string _tempDir;

    public CliTest()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "bis_cli_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, true); } catch { }
    }

    private string RunCli(string args, int expectedExitCode = 0)
    {
        var projectDir = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", "BIS.CLI"));
        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"run --project \"{projectDir}\" --configuration Release --no-build -- {args}",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = _tempDir,
        };
        using var proc = Process.Start(psi)!;
        var output = proc.StandardOutput.ReadToEnd();
        var error = proc.StandardError.ReadToEnd();
        proc.WaitForExit(15000);

        if (proc.ExitCode != expectedExitCode)
        {
            Assert.Fail($"Expected exit code {expectedExitCode}, got {proc.ExitCode}.\nStdout:\n{output}\nStderr:\n{error}");
        }
        return output;
    }

    private string WriteFile(string name, string content)
    {
        var path = Path.Combine(_tempDir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    // ─── SQF lint ──────────────────────────────────────────────────

    [Fact]
    public void LintSqf_CleanFile_NoIssues()
    {
        WriteFile("test.sqf", "hint \"hello\";\n");
        var output = RunCli($"lint sqf {_tempDir}");
        Assert.Contains("no issues found", output);
    }

    [Fact]
    public void LintSqf_DirtyFile_ReportsIssue()
    {
        WriteFile("test.sqf", "Hint \"hello\";\n");
        var output = RunCli($"lint sqf {_tempDir} --exit-code", expectedExitCode: 1);
        Assert.Contains("L-S04", output);
    }

    [Fact]
    public void LintSqf_JsonOutput_ValidJson()
    {
        WriteFile("test.sqf", "Hint \"hello\";\n");
        var output = RunCli($"lint sqf {_tempDir} --json");
        Assert.Contains("L-S04", output);
        Assert.Contains("\"code\"", output);
    }

    // ─── SQF fix ──────────────────────────────────────────────────

    [Fact]
    public void LintSqf_FixFlag_FixesIssues()
    {
        WriteFile("test.sqf", "Hint \"hello\";\n");
        var output = RunCli($"lint sqf {_tempDir} --fix");
        Assert.Contains("auto-fixed", output);
        // File should now be fixed
        var fixedContent = File.ReadAllText(Path.Combine(_tempDir, "test.sqf"));
        Assert.Contains("hint \"hello\"", fixedContent);
    }

    // ─── SQF format ───────────────────────────────────────────────

    [Fact]
    public void FmtSqf_CheckMode_ReportsUnformatted()
    {
        WriteFile("test.sqf", "_x = 1+2;\n");
        var output = RunCli($"fmt sqf {_tempDir} --check", expectedExitCode: 1);
        Assert.Contains("would reformat", output);
    }

    [Fact]
    public void FmtSqf_FormatsInPlace()
    {
        WriteFile("test.sqf", "_x = 1+2;\n");
        var output = RunCli($"fmt sqf {_tempDir}", expectedExitCode: 1);
        var formatted = File.ReadAllText(Path.Combine(_tempDir, "test.sqf"));
        Assert.Contains("1 + 2", formatted);
    }

    [Fact]
    public void FmtSqf_CleanFile_NoOutput()
    {
        WriteFile("test.sqf", "_x = 1 + 2;\n");
        var output = RunCli($"fmt sqf {_tempDir} --check");
        Assert.Contains("all files are clean", output);
    }

    // ─── Config lint ──────────────────────────────────────────────

    [Fact]
    public void LintConfig_CleanFile_NoIssues()
    {
        WriteFile("test.cpp", "class Test {};\n");
        var output = RunCli($"lint config {_tempDir}");
        Assert.Contains("no issues found", output);
    }

    // ─── PBO operations ──────────────────────────────────────────

    [Fact]
    public void PboPack_List_Roundtrip()
    {
        WriteFile("test.txt", "hello world\n");
        var pboPath = Path.Combine(_tempDir, "test.pbo");

        var packOutput = RunCli($"pbo pack {_tempDir} -o {pboPath}");
        Assert.Contains(pboPath, packOutput);

        // List it back
        var listOutput = RunCli($"pbo list {pboPath}");
        Assert.Contains("test.txt", listOutput);
    }

    // ─── Config serialize ─────────────────────────────────────────

    [Fact]
    public void ConfigSerialize_Roundtrip()
    {
        WriteFile("input.cpp", "class Test { value = 42; };\n");
        var outPath = Path.Combine(_tempDir, "output.txt");
        var output = RunCli($"config serialize {Path.Combine(_tempDir, "input.cpp")} -o {outPath}");
        Assert.True(File.Exists(outPath));
        var content = File.ReadAllText(outPath);
        Assert.Contains("value", content);
    }

    // ─── Stringtable lint ─────────────────────────────────────────

    [Fact]
    public void LintStringtable_UnsortedKeys_ReportsWarning()
    {
        WriteFile("stringtable.xml", @"<?xml version=""1.0"" encoding=""utf-8""?>
<Project name=""Test"">
  <Package name=""Test"">
    <Key ID=""STR_B""><Original>B</Original></Key>
    <Key ID=""STR_A""><Original>A</Original></Key>
  </Package>
</Project>");
        var output = RunCli($"lint stringtable {_tempDir} --exit-code", expectedExitCode: 1);
        Assert.Contains("L-L01", output);
    }

    // ─── Preprocessor lint ─────────────────────────────────────────

    [Fact]
    public void LintPreprocessor_MissingInclude_ReportsWarning()
    {
        WriteFile("test.cpp", "#include \"missing.hpp\"\nclass Test {};\n");
        var output = RunCli($"lint preprocessor {_tempDir} --exit-code", expectedExitCode: 1);
        Assert.Contains("PW2", output);
    }

    // ─── PBO lint ─────────────────────────────────────────────────

    [Fact]
    public void LintPbo_ValidPbo_NoIssues()
    {
        WriteFile("test.txt", "hello\n");
        var pboPath = Path.Combine(_tempDir, "test.pbo");
        RunCli($"pbo pack {_tempDir} -o {pboPath} -p test");
        var output = RunCli($"lint pbo {pboPath}");
        Assert.Contains("no issues", output);
    }

    // ─── P3D error cases ─────────────────────────────────────────

    [Fact]
    public void P3dInfo_NonexistentFile_ReportsError()
    {
        var output = RunCli("p3d info /nonexistent.p3d", expectedExitCode: 1);
        Assert.Contains("Description", output);
    }

    [Fact]
    public void P3dValidate_NonexistentFile_ReportsError()
    {
        var output = RunCli("p3d validate /nonexistent.p3d", expectedExitCode: 1);
        Assert.Contains("Description", output);
    }

    // ─── PAA error cases ─────────────────────────────────────────

    [Fact]
    public void PaaAnalyze_NonexistentFile_ReportsError()
    {
        var output = RunCli("paa analyze /nonexistent.paa", expectedExitCode: 1);
        Assert.Contains("Description", output);
    }

    [Fact]
    public void PaaSuggest_NonexistentFile_ReportsError()
    {
        var output = RunCli("paa suggest /nonexistent.paa", expectedExitCode: 1);
        Assert.Contains("Description", output);
    }

    [Fact]
    public void Pipeline_PboPack_LintSqf_FmtSqf_List()
    {
        WriteFile("scripts/test.sqf", "Hint \"hello\";\n_x = 1+2;\n");
        WriteFile("scripts/config.cpp", "class Test {};\n");

        var pboPath = Path.Combine(_tempDir, "test.pbo");
        var packOut = RunCli($"pbo pack {Path.Combine(_tempDir, "scripts")} -o {pboPath} -p test_mod");
        Assert.Contains(pboPath, packOut);

        var listOut = RunCli($"pbo list {pboPath}");
        Assert.Contains("test.sqf", listOut);
        Assert.Contains("config.cpp", listOut);

        var extractDir = Path.Combine(_tempDir, "extracted");
        var pboPathFull = Path.GetFullPath(pboPath);
        var runDir = Path.GetDirectoryName(pboPathFull)!;

        Directory.CreateDirectory(extractDir);
        var psiExtract = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"run --project \"{Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", "BIS.CLI"))}\" --configuration Release --no-build -- pbo extract {pboPathFull} -o {extractDir}",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = runDir,
        };
        using var procExtract = Process.Start(psiExtract)!;
        procExtract.WaitForExit(15000);
        Assert.True(File.Exists(Path.Combine(extractDir, "test.sqf")));

        var psiLint = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"run --project \"{Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", "BIS.CLI"))}\" --configuration Release --no-build -- lint sqf {extractDir} --exit-code",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = runDir,
        };
        using var procLint = Process.Start(psiLint)!;
        var lintOut = procLint.StandardOutput.ReadToEnd();
        procLint.WaitForExit(15000);
        Assert.Contains("L-S04", lintOut);

        var psiFmt = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"run --project \"{Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", "BIS.CLI"))}\" --configuration Release --no-build -- fmt sqf {extractDir}",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = runDir,
        };
        using var procFmt = Process.Start(psiFmt)!;
        var fmtOut = procFmt.StandardOutput.ReadToEnd();
        procFmt.WaitForExit(15000);
        Assert.Contains("reformatted", fmtOut);

        var formattedContent = File.ReadAllText(Path.Combine(extractDir, "test.sqf"));
        Assert.Contains("1 + 2", formattedContent);
    }

    [Fact]
    public void P3dConvert_OdolToMlod_WritesRvmatSidecar_AndHonorsNoSidecars()
    {
        var points = new[]
        {
            new BIS.P3D.MLOD.Point(new BIS.Core.Math.Vector3P(0, 0, 0), BIS.P3D.MLOD.PointFlags.NONE),
            new BIS.P3D.MLOD.Point(new BIS.Core.Math.Vector3P(1, 0, 0), BIS.P3D.MLOD.PointFlags.NONE),
            new BIS.P3D.MLOD.Point(new BIS.Core.Math.Vector3P(0, 1, 0), BIS.P3D.MLOD.PointFlags.NONE),
        };
        var normals = new[]
        {
            new BIS.Core.Math.Vector3P(0, 0, 1),
            new BIS.Core.Math.Vector3P(0, 0, 1),
            new BIS.Core.Math.Vector3P(0, 0, 1),
        };
        var verts = new[]
        {
            new BIS.P3D.MLOD.Vertex(0, 0, 0, 0),
            new BIS.P3D.MLOD.Vertex(1, 0, 1, 0),
            new BIS.P3D.MLOD.Vertex(2, 0, 0, 1),
            new BIS.P3D.MLOD.Vertex(0, 0, 0, 0),
        };
        var face = new BIS.P3D.MLOD.Face(3, verts, BIS.P3D.MLOD.FaceFlags.DEFAULT, "data/t.paa", "mymod/data/mat.rvmat");
        var lod = new BIS.P3D.MLOD.P3DM_LOD(1f, points, normals, new[] { face }, new BIS.P3D.MLOD.Tagg[] { new BIS.P3D.MLOD.EOFTagg() });
        var odol = BIS.P3D.Conversion.MLOD2ODOL.Convert(new BIS.P3D.MLOD.MLOD(new[] { lod }));

        var odolPath = Path.Combine(_tempDir, "model.p3d");
        using (var fs = File.Create(odolPath))
        {
            odol.Write(new BIS.Core.Streams.BinaryWriterEx(fs));
        }

        var withSidecarsOut = Path.Combine(_tempDir, "out_with", "model.mlod");
        Directory.CreateDirectory(Path.GetDirectoryName(withSidecarsOut)!);
        RunCli($"p3d convert \"{odolPath}\" -o \"{withSidecarsOut}\"");
        Assert.True(File.Exists(withSidecarsOut));
        Assert.True(File.Exists(Path.Combine(_tempDir, "out_with", "mymod", "data", "mat.rvmat")));

        var noSidecarsOut = Path.Combine(_tempDir, "out_without", "model.mlod");
        Directory.CreateDirectory(Path.GetDirectoryName(noSidecarsOut)!);
        RunCli($"p3d convert \"{odolPath}\" -o \"{noSidecarsOut}\" --no-sidecars");
        Assert.True(File.Exists(noSidecarsOut));
        Assert.False(File.Exists(Path.Combine(_tempDir, "out_without", "mymod", "data", "mat.rvmat")));
    }

    [Fact]
    public void PboExtract_UnmodifiedConfigBinAndOdol_DerapifiesAndExtractsSidecars()
    {
        var srcDir = Path.Combine(_tempDir, "src_pbo");
        Directory.CreateDirectory(srcDir);

        // Create rapified config.bin that does not reference any path (so reference updater leaves it unmodified)
        var tokens = BIS.Core.Config.ConfigTokenizer.Tokenize("class CfgPatches { class TestMod { units[] = {}; }; };", "config.cpp");
        var paramFile = new BIS.Core.Config.ConfigParser().Parse(tokens);
        using (var fs = File.Create(Path.Combine(srcDir, "config.bin")))
        {
            paramFile.Write(new BIS.Core.Streams.BinaryWriterEx(fs));
        }

        // Create ODOL p3d with embedded rvmat
        var points = new[]
        {
            new BIS.P3D.MLOD.Point(new BIS.Core.Math.Vector3P(0, 0, 0), BIS.P3D.MLOD.PointFlags.NONE),
            new BIS.P3D.MLOD.Point(new BIS.Core.Math.Vector3P(1, 0, 0), BIS.P3D.MLOD.PointFlags.NONE),
            new BIS.P3D.MLOD.Point(new BIS.Core.Math.Vector3P(0, 1, 0), BIS.P3D.MLOD.PointFlags.NONE),
        };
        var normals = new[]
        {
            new BIS.Core.Math.Vector3P(0, 0, 1),
            new BIS.Core.Math.Vector3P(0, 0, 1),
            new BIS.Core.Math.Vector3P(0, 0, 1),
        };
        var verts = new[]
        {
            new BIS.P3D.MLOD.Vertex(0, 0, 0, 0),
            new BIS.P3D.MLOD.Vertex(1, 0, 1, 0),
            new BIS.P3D.MLOD.Vertex(2, 0, 0, 1),
            new BIS.P3D.MLOD.Vertex(0, 0, 0, 0),
        };
        var face = new BIS.P3D.MLOD.Face(3, verts, BIS.P3D.MLOD.FaceFlags.DEFAULT, "t.paa", "test_mod/data/box.rvmat");
        var lod = new BIS.P3D.MLOD.P3DM_LOD(1f, points, normals, new[] { face }, new BIS.P3D.MLOD.Tagg[] { new BIS.P3D.MLOD.EOFTagg() });
        var odol = BIS.P3D.Conversion.MLOD2ODOL.Convert(new BIS.P3D.MLOD.MLOD(new[] { lod }));
        using (var fs = File.Create(Path.Combine(srcDir, "box.p3d")))
        {
            odol.Write(new BIS.Core.Streams.BinaryWriterEx(fs));
        }

        var pboPath = Path.Combine(_tempDir, "mod.pbo");
        RunCli($"pbo pack \"{srcDir}\" -o \"{pboPath}\" -p test_mod");

        var extractDir = Path.Combine(_tempDir, "ext");
        RunCli($"pbo extract \"{pboPath}\" -o \"{extractDir}\"");

        var configCpp = Path.Combine(extractDir, "config.cpp");
        Assert.True(File.Exists(configCpp));
        var configText = File.ReadAllText(configCpp);
        Assert.Contains("CfgPatches", configText);

        var extractedP3d = File.ReadAllBytes(Path.Combine(extractDir, "box.p3d"));
        Assert.Equal("MLOD", System.Text.Encoding.ASCII.GetString(extractedP3d, 0, 4));
        Assert.True(File.Exists(Path.Combine(extractDir, "data", "box.rvmat")));

        var keepDir = Path.Combine(_tempDir, "ext_keep");
        RunCli($"pbo extract \"{pboPath}\" -o \"{keepDir}\" --keep-binarized");
        Assert.True(File.Exists(Path.Combine(keepDir, "config.bin")));
        Assert.False(File.Exists(Path.Combine(keepDir, "config.cpp")));
        var keptP3d = File.ReadAllBytes(Path.Combine(keepDir, "box.p3d"));
        Assert.Equal("ODOL", System.Text.Encoding.ASCII.GetString(keptP3d, 0, 4));
    }

    [Fact]
    public void PboExtract_A3Prefix_ExtractsOwnRvmatButSkipsDefault()
    {
        var srcDir = Path.Combine(_tempDir, "src_a3");
        Directory.CreateDirectory(srcDir);

        var points = new[]
        {
            new BIS.P3D.MLOD.Point(new BIS.Core.Math.Vector3P(0, 0, 0), BIS.P3D.MLOD.PointFlags.NONE),
            new BIS.P3D.MLOD.Point(new BIS.Core.Math.Vector3P(1, 0, 0), BIS.P3D.MLOD.PointFlags.NONE),
            new BIS.P3D.MLOD.Point(new BIS.Core.Math.Vector3P(0, 1, 0), BIS.P3D.MLOD.PointFlags.NONE),
        };
        var normals = new[]
        {
            new BIS.Core.Math.Vector3P(0, 0, 1),
            new BIS.Core.Math.Vector3P(0, 0, 1),
            new BIS.Core.Math.Vector3P(0, 0, 1),
        };
        var verts = new[]
        {
            new BIS.P3D.MLOD.Vertex(0, 0, 0, 0),
            new BIS.P3D.MLOD.Vertex(1, 0, 1, 0),
            new BIS.P3D.MLOD.Vertex(2, 0, 0, 1),
            new BIS.P3D.MLOD.Vertex(0, 0, 0, 0),
        };
        var faces = new[]
        {
            new BIS.P3D.MLOD.Face(3, verts, BIS.P3D.MLOD.FaceFlags.DEFAULT, "t.paa", "a3/test_pkg/data/own.rvmat"),
            new BIS.P3D.MLOD.Face(3, verts, BIS.P3D.MLOD.FaceFlags.DEFAULT, "t.paa", "a3/data_f/default.rvmat"),
        };
        var lod = new BIS.P3D.MLOD.P3DM_LOD(1f, points, normals, faces, new BIS.P3D.MLOD.Tagg[] { new BIS.P3D.MLOD.EOFTagg() });
        var odol = BIS.P3D.Conversion.MLOD2ODOL.Convert(new BIS.P3D.MLOD.MLOD(new[] { lod }));
        using (var fs = File.Create(Path.Combine(srcDir, "item.p3d")))
        {
            odol.Write(new BIS.Core.Streams.BinaryWriterEx(fs));
        }

        var pboPath = Path.Combine(_tempDir, "a3_pkg.pbo");
        RunCli($"pbo pack \"{srcDir}\" -o \"{pboPath}\" -p a3\\test_pkg");

        var extractDir = Path.Combine(_tempDir, "ext_a3");
        RunCli($"pbo extract \"{pboPath}\" -o \"{extractDir}\"");

        Assert.True(File.Exists(Path.Combine(extractDir, "data", "own.rvmat")));
        Assert.False(File.Exists(Path.Combine(extractDir, "a3", "data_f", "default.rvmat")));
    }

    [Fact]
    public void RtmInfo_ReadsMdatAndRtm0101()
    {
        var rtm = new BIS.RTM.RTM(
            new BIS.Core.Math.Vector3P(0, 0, 2f),
            new[] { "pelvis" },
            new[] { 0f, 0.5f },
            new BIS.Core.Math.Matrix4P[,]
            {
                { new BIS.Core.Math.Matrix4P(System.Numerics.Matrix4x4.Identity) },
                { new BIS.Core.Math.Matrix4P(System.Numerics.Matrix4x4.Identity) },
            },
            new[] { new KeyValuePair<string, string>("walkcycles", "1") },
            new[] { (0.25f, "stepSound", "left") });

        var rtmPath = Path.Combine(_tempDir, "test_mdat.rtm");
        rtm.WriteToFile(rtmPath);

        var output = RunCli($"rtm info \"{rtmPath}\"");
        Assert.Contains("RTM_MDAT + RTM_0101", output);
        Assert.Contains("walkcycles=1", output);
    }

    [Fact]
    public void ConfigConvert_RapConfigBinAndRvmat_ProducesValidArmaText()
    {
        var srcDir = Path.Combine(_tempDir, "cfg_conv");
        Directory.CreateDirectory(srcDir);

        var cfgBin = Path.Combine(srcDir, "config.bin");
        var tokens = BIS.Core.Config.ConfigTokenizer.Tokenize(
            "class CfgPatches { class TestAddon { units[] = {}; }; }; class CfgVehicles { class Box { model = \"a3\\box.p3d\"; }; };",
            "config.cpp")
            .Where(t => t.Type != BIS.Core.Config.ConfigTokenType.Newline);
        var pf = new BIS.Core.Config.ConfigParser().Parse(tokens);
        using (var fs = File.Create(cfgBin))
            pf.Write(new BIS.Core.Streams.BinaryWriterEx(fs));

        var infoOut = RunCli($"config info \"{cfgBin}\"");
        Assert.Contains("raP (binarized)", infoOut);

        RunCli($"config convert \"{cfgBin}\"");
        var cfgCpp = Path.Combine(srcDir, "config.cpp");
        Assert.True(File.Exists(cfgCpp));
        var txt = File.ReadAllText(cfgCpp);
        Assert.Contains("\"a3\\box.p3d\"", txt);
        Assert.DoesNotContain("\\\\", txt);

        var lintOut = RunCli($"lint config \"{cfgCpp}\"");
        Assert.Contains("no issues found", lintOut);
    }

    [Fact]
    public void PboExtract_BinarizedSqmFsmBisurfBikb_DerapifiesAll()
    {
        var srcDir = Path.Combine(_tempDir, "src_rap_exts");
        Directory.CreateDirectory(srcDir);

        void WriteRap(string relName, string srcText)
        {
            var tokens = BIS.Core.Config.ConfigTokenizer.Tokenize(srcText, relName)
                .Where(t => t.Type != BIS.Core.Config.ConfigTokenType.Newline);
            var pf = new BIS.Core.Config.ConfigParser().Parse(tokens);
            using var fs = File.Create(Path.Combine(srcDir, relName));
            pf.Write(new BIS.Core.Streams.BinaryWriterEx(fs));
        }

        WriteRap("config.bin", "class CfgPatches { class RapTest { units[] = {}; }; };");
        WriteRap("mission.sqm", "version = 54; class Mission { class Intel { timeOfChanges = 1800; }; };");
        WriteRap("ai.fsm", "class FSM { fsmName = \"TestFSM\"; class States { class Init { name = \"Init\"; }; }; };");
        WriteRap("surf.bisurf", "Density = 1000; thickness = 10; soundEnviron = \"grass\";");
        WriteRap("chat.bikb", "class Sentences { class Hello { text = \"Hi \"\"there\"\"\"; speech[] = { \"\\a3\\hi.wss\" }; }; };");

        var pboPath = Path.Combine(_tempDir, "rap_exts.pbo");
        RunCli($"pbo pack \"{srcDir}\" -o \"{pboPath}\" -p rap_test");

        var extDir = Path.Combine(_tempDir, "ext_rap_exts");
        RunCli($"pbo extract \"{pboPath}\" -o \"{extDir}\"");

        Assert.True(File.Exists(Path.Combine(extDir, "config.cpp")));
        foreach (var file in new[] { "config.cpp", "mission.sqm", "ai.fsm", "surf.bisurf", "chat.bikb" })
        {
            var full = Path.Combine(extDir, file);
            Assert.True(File.Exists(full), $"Missing {file}");
            var bytes = File.ReadAllBytes(full);
            Assert.NotEqual(0, bytes[0]); // not \0raP
        }
        var bikbText = File.ReadAllText(Path.Combine(extDir, "chat.bikb"));
        Assert.Contains("\"\"there\"\"", bikbText);
        Assert.Contains("\"\\a3\\hi.wss\"", bikbText);
    }

    [Fact]
    public void WrpInfo_And_WrpConvert_Read8WvrEditableWrp()
    {
        var wrp = new BIS.WRP.EditableWrp
        {
            LandRangeX = 2,
            LandRangeY = 2,
            TerrainRangeX = 2,
            TerrainRangeY = 2,
            CellSize = 25f,
            Elevation = new[] { 0f, 1f, 2f, 3f },
            MaterialIndex = new ushort[] { 0, 0, 0, 0 },
            MatNames = new[] { "" },
        };
        wrp.Objects.Add(new BIS.WRP.EditableWrpObject
        {
            Model = "a3\\box.p3d",
            ObjectID = 1,
            Transform = new BIS.Core.Math.Matrix4P(System.Numerics.Matrix4x4.Identity),
        });
        wrp.Objects.Add(BIS.WRP.EditableWrpObject.Dummy);

        var wrpPath = Path.Combine(_tempDir, "mini.wrp");
        using (var fs = File.Create(wrpPath))
        using (var bw = new BIS.Core.Streams.BinaryWriterEx(fs))
            wrp.Write(bw);

        var infoOut = RunCli($"wrp info \"{wrpPath}\"");
        Assert.Contains("8WVR (editable)", infoOut);
        Assert.Contains("LandRange:", infoOut);
        Assert.Contains("25", infoOut);

        var convPath = Path.Combine(_tempDir, "mini_out.wrp");
        var convOut = RunCli($"wrp convert \"{wrpPath}\" -o \"{convPath}\"");
        Assert.Contains("8WVR Output:", convOut);
        Assert.True(File.Exists(convPath));
    }
}

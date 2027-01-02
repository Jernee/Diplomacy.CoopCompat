extern alias DiplomacyHarness;
using System.Reflection;
using DiplomacyHarness::DiplomacyCoopCompat;
using Settings = DiplomacyHarness::Diplomacy.Settings;

namespace DiplomacyCoopCompat.Tests;

public sealed class DiplomacyLoaderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("diplomacy-loader").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void A_missing_type_or_member_is_named()
    {
        // The game's own are looked up in the game: the module only gives the types of Diplomacy and MCM.
        var names = new[] { "Diplomacy.Settings.Instance", "TaleWorlds.CampaignSystem.Kingdom._isEliminated",
            "Diplomacy.Settings.NoSuchValue", "Diplomacy.NoSuchType.Get", "TaleWorlds.CampaignSystem.Kingdom._noSuchField", "TaleWorlds.CampaignSystem.NoSuchType.Get" };

        Assert.Equal(names[2..], LoaderRules.Missing(names, name => name.StartsWith("TaleWorlds.") ? null! : typeof(Settings).Assembly.GetType(name)));
    }

    [Fact]
    public void The_first_folder_wins_and_Coops_own_copy_wins_over_all()
    {
        string first = Dll("first", "Shared", "Only"), second = Dll("second", "Shared", "Serilog"), coop = Dll("coop", "Serilog", "Coop.Api");

        var files = LoaderRules.Files([first, second], coop);

        Assert.Equal(["Only", "Serilog", "Shared"], files.Keys.Order());
        Assert.Equal(Path.Combine(first, "Shared.dll"), files["shared"]);
        Assert.Equal(Path.Combine(coop, "Serilog.dll"), files["Serilog"]);
    }

    [Fact]
    public void MCM_is_found_in_another_bin_folder_and_a_missing_folder_is_skipped()
    {
        // The managed Coop hosting keeps Bannerlord.MBOptionScreen without bin\Win64_Shipping_Client.
        Assert.Null(LoaderRules.DllFolder(_folder, "Win64_Shipping_Client", "MCMv5.dll"));
        Assert.Null(LoaderRules.DllFolder(Path.Combine(_folder, "Nowhere"), "Win64_Shipping_Client", "MCMv5.dll"));

        var client = Path.Combine(_folder, "bin", "Gaming.Desktop.x64_Shipping_Client");
        Directory.CreateDirectory(client);
        File.WriteAllBytes(Path.Combine(client, "MCMv5.dll"), []);
        Assert.Equal(client, LoaderRules.DllFolder(_folder, "Win64_Shipping_Client", "MCMv5.dll"));
        // A relative module folder still gives a full path, so Load's compare with assembly.Location holds.
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, _folder);
        Assert.Equal(client, LoaderRules.DllFolder(relative, "Win64_Shipping_Client", "MCMv5.dll"));

        var usual = Path.Combine(_folder, "bin", "Win64_Shipping_Client");
        Directory.CreateDirectory(usual);
        File.WriteAllBytes(Path.Combine(usual, "MCMv5.dll"), []);
        Assert.Equal(usual, LoaderRules.DllFolder(_folder, "Win64_Shipping_Client", "MCMv5.dll"));

        // Two other copies: the same one is picked every time (ordinal order of the full paths).
        var other = Directory.CreateDirectory(Path.Combine(_folder, "copy")).FullName;
        File.WriteAllBytes(Path.Combine(other, "Other.dll"), []);
        var aaa = Directory.CreateDirectory(Path.Combine(other, "aaa")).FullName;
        var zzz = Directory.CreateDirectory(Path.Combine(other, "zzz")).FullName;
        File.WriteAllBytes(Path.Combine(aaa, "Only.dll"), []);
        File.WriteAllBytes(Path.Combine(zzz, "Only.dll"), []);
        Assert.Equal(aaa, LoaderRules.DllFolder(other, "Win64_Shipping_Client", "Only.dll"));

        Assert.Empty(LoaderRules.Files([Path.Combine(_folder, "bin", "Nowhere")], Path.Combine(_folder, "coop")));
        Assert.Equal([Path.Combine(client, "MCMv5.dll")],
            LoaderRules.Files([Path.Combine(_folder, "bin", "Nowhere"), client], Path.Combine(_folder, "coop")).Values);
    }

    [Fact]
    public void An_assembly_the_server_already_loaded_is_used_instead_of_loading_it_again()
    {
        // The managed Coop hosting loads a module's DLLs itself; .NET Core refuses a second copy of a name.
        var file = typeof(DiplomacyLoaderTests).Assembly.Location;
        Assert.Same(typeof(DiplomacyLoaderTests).Assembly, LoaderRules.AlreadyLoaded(AppDomain.CurrentDomain.GetAssemblies(), file));
        Assert.Null(LoaderRules.AlreadyLoaded([], file));

        var otherVersion = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName(typeof(DiplomacyLoaderTests).Assembly.GetName().Name + ", Version=99.0.0.0"),
            System.Reflection.Emit.AssemblyBuilderAccess.RunAndCollect);
        var conflict = Assert.Throws<RefusedException>(() => LoaderRules.AlreadyLoaded([otherVersion], file));
        Assert.Contains("99.0.0.0", conflict.Message);
        Assert.Contains(typeof(DiplomacyLoaderTests).Assembly.GetName().Version.ToString(), conflict.Message);
    }

    [Fact]
    public void A_resolve_request_gets_the_loaded_copy_but_never_a_satellite_or_a_dynamic_assembly()
    {
        var self = typeof(DiplomacyLoaderTests).Assembly;
        Assert.Same(self, LoaderRules.LoadedFor([self], self.GetName().Name!));
        Assert.Same(self, LoaderRules.LoadedFor([self], self.GetName().Name!.ToLowerInvariant()));
        Assert.Same(self, LoaderRules.LoadedFor([self], self.GetName().Name + ", Culture=neutral"));
        Assert.Null(LoaderRules.LoadedFor([self], self.GetName().Name + ", Culture=de-DE"));
        Assert.Null(LoaderRules.LoadedFor([self], self.GetName().Name + ".resources, Culture=de-DE"));
        Assert.True(LoaderRules.IsSatellite("Foo.resources, Version=1.0.0.0, Culture=de-DE, PublicKeyToken=null"));
        Assert.False(LoaderRules.IsSatellite("Foo, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null"));

        var dynamic = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("DiplomacyCoopCompat.Dynamic"), System.Reflection.Emit.AssemblyBuilderAccess.RunAndCollect);
        Assert.Null(LoaderRules.LoadedFor([dynamic], "DiplomacyCoopCompat.Dynamic"));
    }

    [Fact]
    public void The_servers_settings_file_wins_over_the_one_in_Documents()
    {
        var documents = Path.Combine(_folder, "documents.json");
        Assert.Null(LoaderRules.SettingsFile(_folder, documents));
        Assert.Null(LoaderRules.SettingsFile(_folder, null));

        File.WriteAllText(documents, "{}");
        Assert.Equal(documents, LoaderRules.SettingsFile(_folder, documents));
        Assert.Equal(documents, LoaderRules.SettingsFile(null, documents));

        var own = Path.Combine(_folder, "DiplomacySettings_v1.2.json");
        File.WriteAllText(own, "{}");
        Assert.Equal(own, LoaderRules.SettingsFile(_folder, documents));
        Assert.Equal(own, LoaderRules.SettingsFile(_folder, null));
    }

    [Fact]
    public void The_refusal_is_one_line_after_a_line_break_that_the_Server_GUI_shows_in_red()
    {
        var line = LoaderRules.RefusalLine(new TargetInvocationException(new RefusedException("first\r\nsecond")));

        Assert.Equal(Environment.NewLine + "[Diplomacy.CoopCompat] FATAL: the server does not start, Diplomacy can't run on it: first second", line);
        Assert.EndsWith("it: InvalidOperationException: odd", LoaderRules.RefusalLine(new InvalidOperationException("odd")));
        Assert.EndsWith("it: InvalidOperationException: inner reason",
            LoaderRules.RefusalLine(new TypeInitializationException("Diplomacy.Patches.SomePatch", new InvalidOperationException("inner reason"))));
        Assert.EndsWith("it: InvalidOperationException: deep",
            LoaderRules.RefusalLine(new TargetInvocationException(new TypeInitializationException("X", new InvalidOperationException("deep")))));
    }

    [Fact]
    public void Settings_come_from_the_file_and_the_rest_are_Diplomacys_defaults()
    {
        var settings = new Settings { DeclareWarInfluenceCost = 7, EnableInfluenceDecay = false };

        SettingsValues.ReadFile(settings, "{\r\n  \"EnableWarExhaustion\": false,\r\n  \"InfluenceDecayPercentage\": 0.5,\r\n  \"FactionTendency\": 3,\r\n  \"Unknown\": \"x, y\"\r\n}");

        Assert.Equal((false, 0.5f, 3), (settings.EnableWarExhaustion, settings.InfluenceDecayPercentage, settings.FactionTendency));
        Assert.Equal((500, true), (settings.DeclareWarInfluenceCost, settings.EnableInfluenceDecay));
    }

    [Theory]
    [InlineData("{ \"DeclareWarInfluenceCost\": 21x }", "DeclareWarInfluenceCost has the value 21x")]
    [InlineData("{ \"DeclareWarInfluenceCost\": 2.5 }", "DeclareWarInfluenceCost has the value 2.5")]
    [InlineData("{ \"EnableWarExhaustion\": 1 }", "EnableWarExhaustion has the value 1")]
    [InlineData("{ \"InfluenceDecayPercentage\": }", "InfluenceDecayPercentage has the value (nothing)")]
    [InlineData("{ \"EnableWarExhaustion\": false", "it is not a settings file")]
    [InlineData("", "it is not a settings file")]
    public void A_typo_in_the_file_is_named_instead_of_skipped(string json, string reason) =>
        Assert.Equal(reason, Assert.Throws<RefusedException>(() => SettingsValues.ReadFile(new Settings(), json)).Message);

    private string Dll(string folder, params string[] names)
    {
        var path = Directory.CreateDirectory(Path.Combine(_folder, folder)).FullName;
        foreach (var name in names)
            File.WriteAllText(Path.Combine(path, name + ".dll"), "");
        return path;
    }
}

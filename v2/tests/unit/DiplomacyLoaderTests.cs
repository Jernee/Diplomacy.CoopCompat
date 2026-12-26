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
    public void The_servers_settings_file_wins_over_the_one_in_Documents()
    {
        var documents = Path.Combine(_folder, "documents.json");
        Assert.Null(LoaderRules.SettingsFile(_folder, documents));

        File.WriteAllText(documents, "{}");
        Assert.Equal(documents, LoaderRules.SettingsFile(_folder, documents));
        Assert.Equal(documents, LoaderRules.SettingsFile(null, documents));

        var own = Path.Combine(_folder, "DiplomacySettings_v1.2.json");
        File.WriteAllText(own, "{}");
        Assert.Equal(own, LoaderRules.SettingsFile(_folder, documents));
    }

    [Fact]
    public void The_refusal_is_one_line_after_a_line_break_that_the_Server_GUI_shows_in_red()
    {
        var line = LoaderRules.RefusalLine(new TargetInvocationException(new RefusedException("first\r\nsecond")));

        Assert.Equal(Environment.NewLine + "[Diplomacy.CoopCompat] FATAL: the server does not start, Diplomacy can't run on it: first second", line);
        Assert.EndsWith("it: InvalidOperationException: odd", LoaderRules.RefusalLine(new InvalidOperationException("odd")));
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

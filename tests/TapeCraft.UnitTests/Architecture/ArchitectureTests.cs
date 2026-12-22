using ArchUnitNET.Loader;
using ArchUnitNET.xUnitV3;
using TapeCraft.Domain;
using TapeCraft.DomainLogic.SignIn;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using ArchitectureModel = ArchUnitNET.Domain.Architecture;

namespace TapeCraft.UnitTests.Architecture;

/// <summary>The rules of ADR 0001 (docs/adr/0001-stack-and-architecture.md).</summary>
public sealed class ArchitectureTests
{
    private const string Features = "TapeCraft.Api.Features";
    private const string Logic = "TapeCraft.DomainLogic";

    private static readonly ArchitectureModel App =
        new ArchLoader().LoadAssemblies(typeof(Program).Assembly, typeof(SignInService).Assembly, typeof(User).Assembly).Build();

    /// <summary>Every feature of the API and of the domain logic, with the namespace that holds them.</summary>
    public static TheoryData<string, string> FeatureNames()
    {
        var names = new TheoryData<string, string>();
        foreach (var (assembly, root) in new[] { (typeof(Program).Assembly, Features), (typeof(SignInService).Assembly, Logic) })
        {
            var features = assembly.GetTypes()
                .Select(type => type.Namespace ?? "")
                .Where(ns => ns.StartsWith(root + ".", StringComparison.Ordinal))
                .Select(ns => ns[(root.Length + 1)..].Split('.')[0])
                .Distinct()
                .Order();
            foreach (var feature in features) names.Add(root, feature);
        }

        return names;
    }

    [Fact]
    public void The_domain_uses_only_the_base_library()
    {
        var references = typeof(User).Assembly.GetReferencedAssemblies().Select(name => name.Name ?? "");
        Assert.All(references, name => Assert.True(name == "netstandard" || name.StartsWith("System", StringComparison.Ordinal), name));
    }

    [Fact]
    public void The_domain_logic_uses_only_the_domain_and_the_base_library()
    {
        var references = typeof(SignInService).Assembly.GetReferencedAssemblies().Select(name => name.Name ?? "");
        Assert.All(references, name => Assert.True(name == "TapeCraft.Domain" || name.StartsWith("System", StringComparison.Ordinal), name));
    }

    [Fact]
    public void There_is_at_least_one_feature() => Assert.NotEmpty(FeatureNames());

    [Theory]
    [MemberData(nameof(FeatureNames))]
    public void A_feature_does_not_use_another_feature(string root, string feature)
    {
        var own = $@"^{root.Replace(".", @"\.")}\.{feature}(\..+)?$";
        var others = $@"^{root.Replace(".", @"\.")}\.(?!{feature}(\.|$)).+$";
        Types().That().ResideInNamespaceMatching(own)
            .Should().NotDependOnAny(Types().That().ResideInNamespaceMatching(others))
            .WithoutRequiringPositiveResults()
            .Check(App);
    }

    [Fact]
    public void Features_use_the_outside_world_only_through_interfaces() =>
        Types().That().ResideInNamespaceMatching($@"^{Features.Replace(".", @"\.")}(\..+)?$")
            .Should().NotDependOnAny(Classes().That().ResideInNamespaceMatching(@"^TapeCraft\.Api\.Infrastructure(\..+)?$"))
            .Check(App);

    [Fact]
    public void Endpoints_reach_stores_and_Spotify_only_through_a_service() =>
        Types().That().ResideInNamespaceMatching($@"^{Features.Replace(".", @"\.")}(\..+)?$")
            .Should().NotDependOnAny(Interfaces().That().ResideInNamespaceMatching($@"^{Logic.Replace(".", @"\.")}(\..+)?$"))
            .Check(App);

    [Fact]
    public void Infrastructure_and_web_plumbing_do_not_use_features() =>
        Types().That().ResideInNamespaceMatching(@"^TapeCraft\.Api\.(Infrastructure|Web)(\..+)?$")
            .Should().NotDependOnAny(Types().That().ResideInNamespaceMatching($@"^{Features.Replace(".", @"\.")}(\..+)?$"))
            .Check(App);
}

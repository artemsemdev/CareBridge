using CareBridge.BuildingBlocks.Testing.Auth;

namespace BuildingBlocks.Testing.Tests.Auth;

public sealed class PersonaPrincipalTests
{
    public static TheoryData<string, string, string> ExpectedPersonas => new()
    {
        { "cora", "Cora", CareBridgeRoles.CareCoordinator },
        { "dr-lee", "Dr. Lee", CareBridgeRoles.Clinician },
        { "omar", "Omar", CareBridgeRoles.OpsManager },
        { "ava", "Ava", CareBridgeRoles.Auditor },
    };

    [Theory]
    [MemberData(nameof(ExpectedPersonas))]
    public void ToPrincipal_Persona_CarriesSubNameAndRoleClaims(string key, string displayName, string role)
    {
        var persona = Personas.ByKey(key);

        var principal = persona.ToPrincipal();

        principal.ShouldSatisfyAllConditions(
            () => principal.Identity!.IsAuthenticated.ShouldBeTrue(),
            () => principal.Identity!.Name.ShouldBe(displayName),
            () => principal.FindFirst(CareBridgeClaimTypes.Subject)!.Value.ShouldBe($"synthetic-persona-{key}"),
            () => principal.FindFirst(CareBridgeClaimTypes.Name)!.Value.ShouldBe(displayName),
            () => principal.FindAll(CareBridgeClaimTypes.Roles).Select(c => c.Value).ShouldBe([role]),
            () => principal.IsInRole(role).ShouldBeTrue());
    }

    [Fact]
    public void All_FourPersonas_HaveDistinctRolesAndSyntheticEmail()
    {
        var personas = Personas.All;

        personas.ShouldSatisfyAllConditions(
            () => personas.Select(p => p.Role).ShouldBe(
                [CareBridgeRoles.CareCoordinator, CareBridgeRoles.Clinician, CareBridgeRoles.OpsManager, CareBridgeRoles.Auditor]),
            () => personas.ShouldAllBe(p => p.Email.EndsWith("@example.com")));
    }

    [Fact]
    public void ToPrincipal_Cora_IsNotInOtherRoles()
    {
        var principal = Personas.Cora.ToPrincipal();

        principal.IsInRole(CareBridgeRoles.Auditor).ShouldBeFalse();
    }

    [Fact]
    public void ByKey_UnknownPersona_Throws()
    {
        Should.Throw<ArgumentException>(() => Personas.ByKey("mallory"));
    }

    [Fact]
    public Task ToPrincipal_AllPersonas_MatchTheClaimsSnapshot()
    {
        var claims = Personas.All.ToDictionary(
            persona => persona.Key,
            persona => persona.ToPrincipal().Claims.Select(claim => $"{claim.Type}: {claim.Value}").ToList());

        return Verify(claims);
    }
}

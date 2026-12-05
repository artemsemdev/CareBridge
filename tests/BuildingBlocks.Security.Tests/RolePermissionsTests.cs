using System.Reflection;
using System.Security.Claims;
using System.Text.RegularExpressions;
using CareBridge.BuildingBlocks.Security;

namespace BuildingBlocks.Security.Tests;

/// <summary>
/// The permission constants and the role to permission matrix are exactly ADR-018 §4. The ADR is the reviewed source:
/// the test parses its table, so code and decision cannot drift apart.
/// </summary>
public sealed partial class RolePermissionsTests
{
    private static readonly string[] AdrColumns = [Roles.CareCoordinator, Roles.Clinician, Roles.OpsManager, Roles.Auditor];

    [Fact]
    public void Matrix_IsExactlyTheTableInAdr018()
    {
        var adr = ReadAdrMatrix();

        adr.Keys.ToList().ShouldBe([.. Permissions.All], customMessage: "the ADR's permissions, in order");
        foreach (var (permission, ticks) in adr)
        {
            var granted = AdrColumns.Where((_, column) => ticks[column]).ToList();
            RolePermissions.RolesWith(permission).ShouldBe(granted, $"the roles that grant {permission}");
        }
    }

    [Fact]
    public void Permissions_All_ListsEveryConstantOnce()
    {
        var constants = typeof(Permissions).GetNestedTypes()
            .SelectMany(area => area.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(field => field.IsLiteral)
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToList();

        Permissions.All.ShouldBeUnique();
        Permissions.All.ShouldBe(constants, ignoreOrder: true);
        Permissions.All.ShouldAllBe(permission => PermissionShape().IsMatch(permission));
    }

    [Fact]
    public void EveryPermission_IsGrantedToAtLeastOneRole()
    {
        Permissions.All.ShouldAllBe(permission => RolePermissions.RolesWith(permission).Count > 0);
    }

    [Fact]
    public void Roles_AreTheFourAdrRoles()
    {
        Roles.All.ShouldBe(AdrColumns);
        RolePermissions.ByRole.Keys.ShouldBe(AdrColumns, ignoreOrder: true);
    }

    [Fact]
    public void Roles_AreTheRealmRoles_ThatKeycloakAndEntraEmitInTheRolesClaim()
    {
        // The realm file is the single source of the role names: Keycloak imports them as realm roles (mapped to the
        // roles claim), and infra/entra/setup-entra.ps1 creates the same names as app roles on the BFF and every API
        // (#203), which Entra emits in the roles claim. The matrix only grants what these exact names carry.
        var path = Path.Combine(RepositoryRoot(), "infra", "keycloak", "carebridge-realm.json");
        using var realm = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));

        var realmRoles = realm.RootElement.GetProperty("roles").GetProperty("realm").EnumerateArray()
            .Select(role => role.GetProperty("name").GetString())
            .ToList();

        realmRoles.ShouldBe(AdrColumns, ignoreOrder: true);
        File.ReadAllText(Path.Combine(RepositoryRoot(), "infra", "entra", "setup-entra.ps1"))
            .ShouldContain("$realm.roles.realm", customMessage: "setup-entra.ps1 derives the app roles from the realm roles");
    }

    [Fact]
    public void RealmDescriptions_FitKeycloaksColumn()
    {
        // Keycloak stores client and role descriptions in a 255-character column; a longer one fails the realm import
        // and with it the whole local stack.
        var path = Path.Combine(RepositoryRoot(), "infra", "keycloak", "carebridge-realm.json");
        using var realm = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));

        var tooLong = Descriptions(realm.RootElement).Where(description => description.Length > 255).ToList();

        tooLong.ShouldBeEmpty();

        static IEnumerable<string> Descriptions(System.Text.Json.JsonElement element) => element.ValueKind switch
        {
            System.Text.Json.JsonValueKind.Object => element.EnumerateObject().SelectMany(property =>
                property.Name == "description" && property.Value.ValueKind == System.Text.Json.JsonValueKind.String
                    ? [property.Value.GetString()!]
                    : Descriptions(property.Value)),
            System.Text.Json.JsonValueKind.Array => element.EnumerateArray().SelectMany(Descriptions),
            _ => [],
        };
    }

    [Theory]
    [InlineData(Roles.Auditor, Permissions.Audit.Verify, true)]
    [InlineData(Roles.Auditor, Permissions.Cases.Read, false)]
    [InlineData(Roles.OpsManager, Permissions.Coordination.Assign, true)]
    [InlineData(Roles.OpsManager, Permissions.Observations.Read, false)]
    [InlineData(Roles.Clinician, Permissions.Coordination.Write, false)]
    [InlineData("PlatformAdmin", Permissions.Admin.Config, false)]
    public void Grants_SpotChecksOfTheLeastPrivilegeDecisions(string role, string permission, bool expected)
    {
        RolePermissions.Grants(role, permission).ShouldBe(expected);
    }

    [Fact]
    public void For_SeveralRoles_IsTheUnionInMatrixOrder()
    {
        var permissions = RolePermissions.For([Roles.Auditor, Roles.OpsManager, "Unknown"]);

        permissions.ShouldBe(Permissions.All.Where(p => RolePermissions.Grants(Roles.Auditor, p) || RolePermissions.Grants(Roles.OpsManager, p)));
    }

    [Fact]
    public void For_AnonymousPrincipal_IsEmpty()
    {
        var anonymous = new ClaimsPrincipal();

        RolePermissions.For(anonymous).ShouldBeEmpty();
    }

    [Fact]
    public void RolesWith_UnknownPermission_Throws()
    {
        Should.Throw<ArgumentException>(() => RolePermissions.RolesWith("cases.delete"));
    }

    /// <summary>Parses the "Capability | Permission | Cora | Dr. Lee | Omar | Ava" table of ADR-018 §4.</summary>
    private static Dictionary<string, bool[]> ReadAdrMatrix()
    {
        var path = Path.Combine(RepositoryRoot(), "docs", "decisions", "018-identity-oidc-bff.md");
        var rows = new Dictionary<string, bool[]>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(path))
        {
            var match = MatrixRow().Match(line);
            if (match.Success)
            {
                var ticks = match.Groups["tick"].Captures.Select(capture => capture.Value.Trim() == "✓").ToArray();
                ticks.Length.ShouldBe(AdrColumns.Length, line);
                rows.Add(match.Groups["permission"].Value, ticks);
            }
        }

        rows.ShouldNotBeEmpty($"no matrix rows found in {path}");
        return rows;
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "CareBridge.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Run the tests from the repository: CareBridge.slnx was not found.");
    }

    // | Cases: read | `cases.read` | ✓ | ✓ | ✓ | — |
    [GeneratedRegex(@"^\|[^|]+\|\s*`(?<permission>[a-z.-]+)`\s*(\|(?<tick>[^|]+))+\|\s*$")]
    private static partial Regex MatrixRow();

    [GeneratedRegex(@"^[a-z]+\.[a-z-]+$")]
    private static partial Regex PermissionShape();
}

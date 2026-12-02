using ArchFixture.Alpha.Contracts;
using ArchFixture.Alpha.Domain;
using ArchFixture.Beta.Api;
using CareBridge.Shared.Contracts.Enums;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ArchFixture.Beta.Domain;

/// <summary>An aggregate that breaks every Domain rule on purpose.</summary>
public sealed class BetaGadget
{
    public Guid Id { get; set; }

    /// <summary>VIOLATION (cross-context): depends on another context's Domain.</summary>
    public AlphaWidget? Widget { get; set; }

    /// <summary>VIOLATION (legacy): depends on v0.6 code.</summary>
    public CaseStatus LegacyStatus { get; set; }

    /// <summary>VIOLATION (Domain depends on Api).</summary>
    public static Guid Handle(AlphaWidgetCreated created) => BetaGadgetEndpoint.On(created);

    /// <summary>VIOLATION (Domain depends on ASP.NET Core).</summary>
    public static IResult ToResult(BetaGadget gadget) => Results.Ok(gadget);
}

/// <summary>VIOLATION (Domain depends on EF Core): the domain owns a DbContext.</summary>
public sealed class BetaDbContext(DbContextOptions<BetaDbContext> options) : DbContext(options)
{
    public DbSet<BetaGadget> Gadgets => Set<BetaGadget>();
}

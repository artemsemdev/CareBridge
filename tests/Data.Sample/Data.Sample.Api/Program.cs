using CareBridge.BuildingBlocks.Data;
using Data.Sample.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddCareBridgeDbContext<SampleDbContext>(SampleDbContext.ConnectionName);

var app = builder.Build();

app.MapDefaultEndpoints();

app.MapGet("/sample-items", async (SampleDbContext db, CancellationToken cancellationToken) =>
    await db.SampleItems
        .AsNoTracking()
        .OrderBy(item => item.DueAt)
        .Select(item => new SampleItemResponse(item.Id, item.Name, item.Status, item.DueAt))
        .ToListAsync(cancellationToken));

await app.RunAsync();

/// <summary>A sample item as the API returns it.</summary>
internal sealed record SampleItemResponse(Guid Id, string Name, SampleItemStatus Status, DateTimeOffset DueAt);

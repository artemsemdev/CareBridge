using ArchFixture.Alpha.Contracts;
using ArchFixture.Alpha.Domain;
using Microsoft.AspNetCore.Http;

namespace ArchFixture.Alpha.Api;

/// <summary>Clean: ASP.NET Core in the Api, plus its own Domain and Contracts.</summary>
public static class AlphaWidgetEndpoint
{
    public static IResult Get(AlphaWidget widget) => Results.Ok(widget);

    public static AlphaWidgetCreated Created(AlphaWidget widget, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(widget);
        return new AlphaWidgetCreated(widget.Id, at);
    }
}

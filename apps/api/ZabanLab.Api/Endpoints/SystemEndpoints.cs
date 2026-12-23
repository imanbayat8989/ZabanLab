using ZabanLab.Api.Configuration;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.System;

namespace ZabanLab.Api.Endpoints;

/// <summary>
/// Endpoints that describe this API instance.
/// </summary>
public static class SystemEndpoints
{
    public static RouteGroupBuilder MapSystemEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/system/info", async (ISender sender, CancellationToken cancellationToken) =>
            {
                var info = await sender.SendAsync(new GetSystemInfoQuery(ApiVersions.Current), cancellationToken);

                return Results.Ok(info);
            })
            .WithTags("System")
            .WithName("GetSystemInfo")
            .WithSummary("Runtime information about this API instance.")
            .WithDescription("Returns versions, environment and integration settings. It returns no secrets.")
            .Produces<SystemInfoDto>(StatusCodes.Status200OK)
            .AllowAnonymous();

        return group;
    }
}

using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.System;

/// <summary>
/// Returns runtime information about the API. No secrets are included.
/// </summary>
public sealed record GetSystemInfoQuery(string ApiVersion = "v1") : IQuery<SystemInfoDto>;

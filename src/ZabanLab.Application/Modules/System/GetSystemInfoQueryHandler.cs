using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.System;

public sealed class GetSystemInfoQueryHandler : IRequestHandler<GetSystemInfoQuery, SystemInfoDto>
{
    private readonly ISystemInfoProvider _systemInfo;
    private readonly IDateTimeProvider _clock;

    public GetSystemInfoQueryHandler(ISystemInfoProvider systemInfo, IDateTimeProvider clock)
    {
        _systemInfo = systemInfo;
        _clock = clock;
    }

    public Task<SystemInfoDto> Handle(GetSystemInfoQuery request, CancellationToken cancellationToken)
    {
        var runtime = _systemInfo.GetRuntimeInfo();

        var dto = new SystemInfoDto(
            runtime.ApplicationName,
            runtime.Version,
            runtime.EnvironmentName,
            runtime.Framework,
            runtime.OperatingSystem,
            runtime.DatabaseProvider,
            new AiServiceInfo(runtime.AiServiceBaseUrl, runtime.AiServiceTimeoutSeconds),
            runtime.StartedAtUtc,
            _clock.UtcNow,
            runtime.SupportedApiVersions,
            request.ApiVersion);

        return Task.FromResult(dto);
    }
}

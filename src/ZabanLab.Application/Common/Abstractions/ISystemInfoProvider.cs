using ZabanLab.Application.Common.Models.System;

namespace ZabanLab.Application.Common.Abstractions;

/// <summary>
/// Gives the running system facts without leaking secrets. Implemented next to the host.
/// </summary>
public interface ISystemInfoProvider
{
    SystemRuntimeInfo GetRuntimeInfo();
}

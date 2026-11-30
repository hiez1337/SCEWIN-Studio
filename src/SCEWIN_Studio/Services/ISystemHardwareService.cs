using SCEWIN_Studio.Models;

namespace SCEWIN_Studio.Services;

public interface ISystemHardwareService
{
    SystemHardwareInfo GetLocalHardwareInfo();
}

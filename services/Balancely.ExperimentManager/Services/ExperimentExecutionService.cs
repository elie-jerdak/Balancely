
using Balancely.ExperimentManager.Models;

namespace Balancely.ExperimentManager.Services;

public sealed class ExperimentExecutionService
{
    public bool TryStart(ExperimentSession session)
    {
        return session.TryStart();
    }

    public bool TryStop(ExperimentSession session)
    {
        return session.TryStop();
    }
}

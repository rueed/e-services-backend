using System.ComponentModel.DataAnnotations;

namespace PerformanceApi.Models;
/*OvertimeRequest stores the current state, while OvertimeHistoryEvent preserves the entire journey.*/
public enum OvertimeHistoryAction
{
    Submitted,
    Approved,
    Returned,
    Reapproved,
    Resubmitted,
    Rejected
}

public class OvertimeHistoryEvent
{
    public int Id { get; private set; }
    public int OvertimeRequestId { get; private set; }
    public OvertimeRequest OvertimeRequest { get; private set; } = null!;//null-forgiving operator
    public OvertimeHistoryAction Action { get; private set; }
    public int ActorId { get; private set; }//the manager or the one how edit the status of the overtime request 

    [MaxLength(32)]
    public string ActorPosition { get; private set; } = string.Empty;

    [MaxLength(32)]
    public string? PreviousStatus { get; private set; }

    [MaxLength(32)]
    public string NewStatus { get; private set; } = string.Empty;

    [MaxLength(20)]
    public string? PreviousCompensationType { get; private set; }

    [MaxLength(20)]
    public string? CompensationType { get; private set; }

    [MaxLength(500)]
    public string? ReturnReason { get; private set; }

    public DateTime ActionAtUtc { get; private set; }// date and time at which the action occured

    private OvertimeHistoryEvent() { }

    // Capture the old values before the caller changes the request.
    public OvertimeHistoryEvent(
        OvertimeRequest request,
        OvertimeHistoryAction action,
        int actorId,
        string actorPosition,
        string newStatus,
        string? compensationType,
        string? returnReason,
        DateTime actionAtUtc)
    {
        OvertimeRequest = request;
        Action = action;
        ActorId = actorId;
        ActorPosition = actorPosition;
        PreviousStatus = action == OvertimeHistoryAction.Submitted ? null : request.Status;
        PreviousCompensationType = action == OvertimeHistoryAction.Submitted ? null : request.CompensationType;
        NewStatus = newStatus;
        CompensationType = compensationType;
        ReturnReason = returnReason;
        ActionAtUtc = actionAtUtc;
    }
}

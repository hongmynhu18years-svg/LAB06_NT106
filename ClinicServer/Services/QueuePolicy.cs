namespace ClinicServer.Services;

public record QueueEntry(
    int QueueId,
    int VisitId,
    int RoomNumber,
    int TicketNumber,
    string QueueType,
    int BaseWeight,
    int AgingScore,
    DateTime CreatedAt
);

public static class QueuePolicy
{
    public static int GetBaseWeight(string queueType) => queueType switch
    {
        "RETURN" => 5,
        "APPOINTMENT" => 3,
        _ => 1
    };
}

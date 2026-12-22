using System.Text.Json;

namespace ClinicClient.Services;

public sealed class MedicalRecordService
{
    public string BuildCompleteVisitPayload(int visitId, int roomNumber, string notes, string orderCode, string sha256)
        => JsonSerializer.Serialize(new
        {
            command = "COMPLETE_VISIT",
            visitId,
            roomNumber,
            notes,
            orderCode,
            sha256
        });
}

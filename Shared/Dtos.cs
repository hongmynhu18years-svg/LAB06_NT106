namespace Shared;

public record PatientDto(long Id, string Name, string Phone);

public record VisitDto(
    long Id, long PatientId, string PatientName, int QueueNumber,
    string VisitType, string Status, bool HasHearingDone, bool HasEndoscopyDone,
    int P1Position, string CreatedAt, string ReturnedAt, string UpdatedAt);

public record RecordDto(
    long Id, long VisitId, string Type, string Description,
    string FileName, string Sha256, long FileSize, string CreatedAt);

public record PrescriptionDto(
    long Id, long VisitId, string Content, string NextVisitOrder,
    string RevisitDate, bool NextOrderUsed, string CreatedAt);

public record RegisterReq(string IdempotencyKey, long PatientId, string Name, string Phone, string VisitType);
public record RegisterRes(long VisitId, long PatientId, int QueueNumber, string Status, bool Reused);
public record CallNextReq(string Room);
public record OrderTestReq(long VisitId, string Room);
public record UploadResultReq(long VisitId, string Type, string Description, string FileName);
public record UploadResultRes(long RecordId, string Sha256, string SavedPath, string Status);
public record PrescribeReq(long VisitId, string Content, string NextVisitOrder, string RevisitDate);
public record VisitIdReq(long VisitId);
public record IdReq(long Id);

public record StateRes(List<VisitDto> Visits, List<PatientDto> Patients, int ApptStreak, bool LastWasReturn);
public record HistoryRes(PatientDto Patient, List<VisitDto> Visits, List<RecordDto> Records, List<PrescriptionDto> Prescriptions);

public static class Labels
{
    public static string Ticket(int num, string visitType) => $"{(visitType == "APPT" ? "H" : "V")}-{num}";

    public static string StatusText(string status) => status switch
    {
        "WAIT_P1" => "Chờ Phòng 1",
        "IN_P1" => "Đang khám P1",
        "WAIT_P2" => "Chờ P2 (Thính lực)",
        "IN_P2" => "Đang đo P2",
        "WAIT_P3" => "Chờ P3 (Nội soi)",
        "IN_P3" => "Đang nội soi P3",
        "WAIT_P1_RETURN" => "Quay lại chờ P1",
        "WAIT_PHARMACY" => "Chờ quầy thuốc",
        "READY_PHARMACY" => "Mời đến lấy thuốc",
        "DONE" => "Đã phát thuốc",
        _ => status
    };
}
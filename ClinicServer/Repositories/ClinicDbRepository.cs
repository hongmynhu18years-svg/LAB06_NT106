using System.Data;
using Microsoft.Data.SqlClient;
using ClinicServer.Services;

namespace ClinicServer.Repositories;

public sealed class ClinicDbRepository
{
    private readonly string _connectionString;
    public ClinicDbRepository(string connectionString) => _connectionString = connectionString;

    public async Task<bool> CanConnectAsync(CancellationToken ct)
    {
        try
        {
            await using var conn = new SqlConnection(_connectionString);
            await conn.OpenAsync(ct);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task<(int VisitId, int TicketNumber, bool IsDuplicate)> RegisterAsync(
        string idempotencyKey, string patientName, int roomNumber, string visitType, int baseWeight, CancellationToken ct)
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        const string checkSql = "SELECT VisitId, TicketNumber FROM dbo.RegistrationIdempotency WHERE IdempotencyKey = @Key;";
        await using (var cmd = new SqlCommand(checkSql, conn, (SqlTransaction)tx))
        {
            cmd.Parameters.AddWithValue("@Key", idempotencyKey);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct))
            {
                int v = r.GetInt32(0), t = r.GetInt32(1);
                await tx.CommitAsync(ct);
                return (v, t, true);
            }
        }

        int patientId;
        const string pSql = @"
            INSERT INTO dbo.Patients (FullName, Phone)
            OUTPUT INSERTED.PatientId
            VALUES (@Name, N'0000000000');";
        await using (var cmd = new SqlCommand(pSql, conn, (SqlTransaction)tx))
        {
            cmd.Parameters.AddWithValue("@Name", patientName);
            patientId = (int)(await cmd.ExecuteScalarAsync(ct))!;
        }

        const string counterSql = @"
            UPDATE dbo.QueueCounters WITH (UPDLOCK, ROWLOCK)
            SET LastTicketNumber = LastTicketNumber + 1
            OUTPUT INSERTED.LastTicketNumber
            WHERE RoomNumber = @Room;";
        int ticketNumber;
        await using (var cmd = new SqlCommand(counterSql, conn, (SqlTransaction)tx))
        {
            cmd.Parameters.AddWithValue("@Room", roomNumber);
            ticketNumber = (int)(await cmd.ExecuteScalarAsync(ct))!;
        }

        const string visitSql = @"
            INSERT INTO dbo.Visits (PatientId, VisitType, RoomNumber, Status)
            OUTPUT INSERTED.VisitId
            VALUES (@PatientId, @Type, @Room, N'WAITING');";
        int visitId;
        await using (var cmd = new SqlCommand(visitSql, conn, (SqlTransaction)tx))
        {
            cmd.Parameters.AddWithValue("@PatientId", patientId);
            cmd.Parameters.AddWithValue("@Type", visitType);
            cmd.Parameters.AddWithValue("@Room", roomNumber);
            visitId = (int)(await cmd.ExecuteScalarAsync(ct))!;
        }

        const string qSql = @"
            INSERT INTO dbo.QueueItems (VisitId, RoomNumber, TicketNumber, QueueType, BaseWeight, Status)
            VALUES (@VisitId, @Room, @Ticket, @Type, @Weight, N'WAITING');";
        await using (var cmd = new SqlCommand(qSql, conn, (SqlTransaction)tx))
        {
            cmd.Parameters.AddWithValue("@VisitId", visitId);
            cmd.Parameters.AddWithValue("@Room", roomNumber);
            cmd.Parameters.AddWithValue("@Ticket", ticketNumber);
            cmd.Parameters.AddWithValue("@Type", visitType);
            cmd.Parameters.AddWithValue("@Weight", baseWeight);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        const string idemSql = @"
            INSERT INTO dbo.RegistrationIdempotency (IdempotencyKey, VisitId, TicketNumber, RoomNumber)
            VALUES (@Key, @VisitId, @Ticket, @Room);";
        await using (var cmd = new SqlCommand(idemSql, conn, (SqlTransaction)tx))
        {
            cmd.Parameters.AddWithValue("@Key", idempotencyKey);
            cmd.Parameters.AddWithValue("@VisitId", visitId);
            cmd.Parameters.AddWithValue("@Ticket", ticketNumber);
            cmd.Parameters.AddWithValue("@Room", roomNumber);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
        return (visitId, ticketNumber, false);
    }

    public async Task SaveOrderAsync(int visitId, string orderCode, string imagePath, string sha256, string notes, CancellationToken ct)
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        const string sql = @"
            IF NOT EXISTS (SELECT 1 FROM dbo.Orders WHERE VisitId = @VisitId AND OrderCode = @Code)
            INSERT INTO dbo.Orders (VisitId, OrderCode, ImagePath, Sha256Hash, ResultSummary)
            VALUES (@VisitId, @Code, @Path, @Hash, @Notes);";
        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@VisitId", visitId);
        cmd.Parameters.AddWithValue("@Code", string.IsNullOrWhiteSpace(orderCode) ? "ORD_DEFAULT" : orderCode);
        cmd.Parameters.AddWithValue("@Path", imagePath);
        cmd.Parameters.AddWithValue("@Hash", sha256);
        cmd.Parameters.AddWithValue("@Notes", notes);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}

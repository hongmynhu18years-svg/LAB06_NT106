using System.Data;
using Microsoft.Data.SqlClient;

namespace ClinicServer.Repositories;

public sealed class RegistrationRepository
{
    private readonly string _connectionString;
    public RegistrationRepository(string connectionString) => _connectionString = connectionString;

    public async Task<(int VisitId, int TicketNumber, bool IsDuplicate)> RegisterWithIdempotencyAsync(
        string idempotencyKey,
        int patientId,
        int roomNumber,
        string visitType,
        int baseWeight,
        CancellationToken ct)
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        const string checkSql = @"
            SELECT VisitId, TicketNumber FROM dbo.RegistrationIdempotency
            WHERE IdempotencyKey = @Key;";
        await using (var checkCmd = new SqlCommand(checkSql, conn, (SqlTransaction)tx))
        {
            checkCmd.Parameters.AddWithValue("@Key", idempotencyKey);
            await using var reader = await checkCmd.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                int existingVisit = reader.GetInt32(0);
                int existingTicket = reader.GetInt32(1);
                await tx.CommitAsync(ct);
                return (existingVisit, existingTicket, true);
            }
        }

        const string counterSql = @"
            UPDATE dbo.QueueCounters WITH (UPDLOCK, ROWLOCK)
            SET LastTicketNumber = LastTicketNumber + 1
            OUTPUT INSERTED.LastTicketNumber
            WHERE RoomNumber = @Room;";
        int ticketNumber;
        await using (var counterCmd = new SqlCommand(counterSql, conn, (SqlTransaction)tx))
        {
            counterCmd.Parameters.AddWithValue("@Room", roomNumber);
            ticketNumber = (int)(await counterCmd.ExecuteScalarAsync(ct))!;
        }

        const string visitSql = @"
            INSERT INTO dbo.Visits (PatientId, VisitType, RoomNumber, Status)
            OUTPUT INSERTED.VisitId
            VALUES (@PatientId, @Type, @Room, N'WAITING');";
        int visitId;
        await using (var visitCmd = new SqlCommand(visitSql, conn, (SqlTransaction)tx))
        {
            visitCmd.Parameters.AddWithValue("@PatientId", patientId);
            visitCmd.Parameters.AddWithValue("@Type", visitType);
            visitCmd.Parameters.AddWithValue("@Room", roomNumber);
            visitId = (int)(await visitCmd.ExecuteScalarAsync(ct))!;
        }

        const string queueSql = @"
            INSERT INTO dbo.QueueItems (VisitId, RoomNumber, TicketNumber, QueueType, BaseWeight, Status)
            VALUES (@VisitId, @Room, @Ticket, @Type, @Weight, N'WAITING');";
        await using (var queueCmd = new SqlCommand(queueSql, conn, (SqlTransaction)tx))
        {
            queueCmd.Parameters.AddWithValue("@VisitId", visitId);
            queueCmd.Parameters.AddWithValue("@Room", roomNumber);
            queueCmd.Parameters.AddWithValue("@Ticket", ticketNumber);
            queueCmd.Parameters.AddWithValue("@Type", visitType);
            queueCmd.Parameters.AddWithValue("@Weight", baseWeight);
            await queueCmd.ExecuteNonQueryAsync(ct);
        }

        const string idemSql = @"
            INSERT INTO dbo.RegistrationIdempotency (IdempotencyKey, VisitId, TicketNumber, RoomNumber)
            VALUES (@Key, @VisitId, @Ticket, @Room);";
        await using (var idemCmd = new SqlCommand(idemSql, conn, (SqlTransaction)tx))
        {
            idemCmd.Parameters.AddWithValue("@Key", idempotencyKey);
            idemCmd.Parameters.AddWithValue("@VisitId", visitId);
            idemCmd.Parameters.AddWithValue("@Ticket", ticketNumber);
            idemCmd.Parameters.AddWithValue("@Room", roomNumber);
            await idemCmd.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
        return (visitId, ticketNumber, false);
    }
}

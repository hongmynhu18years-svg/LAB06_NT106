namespace ClinicServer.Services;

public sealed class PatientFlowService
{
    public int ResolveNextRoom(int currentRoom, bool needsAudio, bool needsEndoscopy)
    {
        if (currentRoom == 1 && needsAudio) return 2;
        if (currentRoom == 1 && needsEndoscopy) return 3;
        if (currentRoom is 2 or 3) return 1;
        return 4;
    }
}

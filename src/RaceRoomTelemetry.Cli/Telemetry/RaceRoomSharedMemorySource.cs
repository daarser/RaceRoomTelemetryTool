using System.IO.MemoryMappedFiles;
using System.Runtime.Versioning;

namespace RaceRoomTelemetry.Cli.Telemetry;

internal sealed class RaceRoomSharedMemorySource : IDisposable
{
    private const string SharedMemoryName = "$R3E";
    private const int SharedDataSize = 44024;

    private readonly MemoryMappedFile _mapping;
    private readonly MemoryMappedViewAccessor _view;
    private readonly byte[] _buffer = new byte[SharedDataSize];

    private RaceRoomSharedMemorySource(MemoryMappedFile mapping)
    {
        _mapping = mapping;
        _view = mapping.CreateViewAccessor(0, SharedDataSize, MemoryMappedFileAccess.Read);
    }

    [SupportedOSPlatform("windows")]
    public static RaceRoomSharedMemorySource Open()
    {
        try
        {
            return new RaceRoomSharedMemorySource(
                MemoryMappedFile.OpenExisting(SharedMemoryName, MemoryMappedFileRights.Read));
        }
        catch (FileNotFoundException exception)
        {
            throw new RaceRoomNotRunningException(
                "RaceRoom shared memory was not found. Start RaceRoom and enter a session before recording.",
                exception);
        }
    }

    public RaceRoomFrame ReadFrame()
    {
        var bytesRead = _view.ReadArray(0, _buffer, 0, _buffer.Length);
        if (bytesRead != _buffer.Length)
        {
            throw new IOException(
                $"Could not read the complete RaceRoom shared-memory block ({bytesRead}/{_buffer.Length} bytes).");
        }

        return RaceRoomDataParser.Parse(_buffer);
    }

    public void Dispose()
    {
        _view.Dispose();
        _mapping.Dispose();
    }
}

internal sealed class RaceRoomNotRunningException : IOException
{
    public RaceRoomNotRunningException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

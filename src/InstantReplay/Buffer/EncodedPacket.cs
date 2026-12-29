namespace InstantReplay.Buffer;

/// <param name="Data">Only valid while it is being handed over; whoever keeps it copies it.</param>
record EncodedPacket(ReadOnlyMemory<byte> Data, long Pts, long Duration, bool IsKey);

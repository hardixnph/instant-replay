namespace InstantReplay.Buffer;

record EncodedPacket(byte[] Data, long Pts, long Duration, bool IsKey);

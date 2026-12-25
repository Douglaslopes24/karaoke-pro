using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace KaraokePro.Server.Discovery;

internal enum DnsType : ushort
{
    A = 1,
    Ptr = 12,
    Txt = 16,
    Aaaa = 28,
    Srv = 33,
    Nsec = 47,
    Any = 255,
}

internal sealed record DnsQuestion(string Name, DnsType Type, bool UnicastResponse);

internal sealed record DnsRecord(string Name, DnsType Type, uint Ttl, byte[] Data, bool CacheFlush)
{
    public static DnsRecord Address(string name, IPAddress address, uint ttl) => new(name, DnsType.A, ttl, address.GetAddressBytes(), true);

    public static DnsRecord Pointer(string name, string target, uint ttl) => new(name, DnsType.Ptr, ttl, DnsMessage.EncodeName(target), false);

    public static DnsRecord Service(string name, string host, int port, uint ttl)
    {
        var target = DnsMessage.EncodeName(host);
        var data = new byte[6 + target.Length];
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), (ushort)port);
        target.CopyTo(data, 6);
        return new DnsRecord(name, DnsType.Srv, ttl, data, true);
    }

    public static DnsRecord Text(string name, uint ttl, params ReadOnlySpan<string> entries)
    {
        using var data = new MemoryStream();
        foreach (var entry in entries)
        {
            var bytes = Encoding.UTF8.GetBytes(entry);
            data.WriteByte((byte)Math.Min(bytes.Length, 255));
            data.Write(bytes.AsSpan(0, Math.Min(bytes.Length, 255)));
        }

        return new DnsRecord(name, DnsType.Txt, ttl, data.ToArray(), true);
    }

    /// <summary>
    /// Diz que o nome só tem endereço IPv4. Sem isso, iPhones e iPads esperam alguns segundos
    /// por uma resposta IPv6 que nunca chega.
    /// </summary>
    public static DnsRecord OnlyHasAddress(string name, uint ttl)
    {
        var next = DnsMessage.EncodeName(name);
        var data = new byte[next.Length + 3];
        next.CopyTo(data, 0);
        data[next.Length] = 0;
        data[next.Length + 1] = 1;
        data[next.Length + 2] = 0x40;
        return new DnsRecord(name, DnsType.Nsec, ttl, data, true);
    }
}

/// <summary>Leitura e escrita das mensagens DNS usadas pelo mDNS (RFC 1035 e 6762), só o necessário.</summary>
internal sealed class DnsMessage
{
    private const int MaxLabel = 63;
    private const int MaxNameJumps = 32;

    public ushort Id { get; init; }

    public bool IsResponse { get; init; }

    public List<DnsQuestion> Questions { get; init; } = [];

    public List<DnsRecord> Answers { get; init; } = [];

    public List<DnsRecord> Authorities { get; init; } = [];

    public List<DnsRecord> Additionals { get; init; } = [];

    /// <summary>Interpreta um pacote. Devolve nulo se estiver malformado: vem da rede, não se confia nele.</summary>
    public static DnsMessage? TryParse(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 12)
        {
            return null;
        }

        try
        {
            var flags = BinaryPrimitives.ReadUInt16BigEndian(packet[2..]);
            var counts = (
                Questions: BinaryPrimitives.ReadUInt16BigEndian(packet[4..]),
                Answers: BinaryPrimitives.ReadUInt16BigEndian(packet[6..]),
                Authorities: BinaryPrimitives.ReadUInt16BigEndian(packet[8..]),
                Additionals: BinaryPrimitives.ReadUInt16BigEndian(packet[10..]));
            var message = new DnsMessage
            {
                Id = BinaryPrimitives.ReadUInt16BigEndian(packet),
                IsResponse = (flags & 0x8000) != 0,
            };

            var offset = 12;
            for (var i = 0; i < counts.Questions; i++)
            {
                var name = ReadName(packet, ref offset);
                var type = BinaryPrimitives.ReadUInt16BigEndian(packet[offset..]);
                var dnsClass = BinaryPrimitives.ReadUInt16BigEndian(packet[(offset + 2)..]);
                offset += 4;
                message.Questions.Add(new DnsQuestion(name, (DnsType)type, (dnsClass & 0x8000) != 0));
            }

            ReadRecords(packet, ref offset, counts.Answers, message.Answers);
            ReadRecords(packet, ref offset, counts.Authorities, message.Authorities);
            ReadRecords(packet, ref offset, counts.Additionals, message.Additionals);
            return message;
        }
        catch (Exception error) when (error is ArgumentOutOfRangeException or IndexOutOfRangeException or FormatException)
        {
            return null;
        }
    }

    public byte[] ToBytes()
    {
        using var stream = new MemoryStream(512);
        WriteUInt16(stream, Id);
        WriteUInt16(stream, IsResponse ? (ushort)0x8400 : (ushort)0);
        WriteUInt16(stream, (ushort)Questions.Count);
        WriteUInt16(stream, (ushort)Answers.Count);
        WriteUInt16(stream, (ushort)Authorities.Count);
        WriteUInt16(stream, (ushort)Additionals.Count);
        foreach (var question in Questions)
        {
            stream.Write(EncodeName(question.Name));
            WriteUInt16(stream, (ushort)question.Type);
            WriteUInt16(stream, (ushort)(question.UnicastResponse ? 0x8001 : 0x0001));
        }

        foreach (var record in Answers.Concat(Authorities).Concat(Additionals))
        {
            stream.Write(EncodeName(record.Name));
            WriteUInt16(stream, (ushort)record.Type);
            WriteUInt16(stream, (ushort)(record.CacheFlush ? 0x8001 : 0x0001));
            WriteUInt16(stream, (ushort)(record.Ttl >> 16));
            WriteUInt16(stream, (ushort)record.Ttl);
            WriteUInt16(stream, (ushort)record.Data.Length);
            stream.Write(record.Data);
        }

        return stream.ToArray();
    }

    internal static byte[] EncodeName(string name)
    {
        using var stream = new MemoryStream(name.Length + 2);
        foreach (var label in SplitLabels(name))
        {
            var bytes = Encoding.UTF8.GetBytes(label);
            var length = Math.Min(bytes.Length, MaxLabel);
            stream.WriteByte((byte)length);
            stream.Write(bytes.AsSpan(0, length));
        }

        stream.WriteByte(0);
        return stream.ToArray();
    }

    /// <summary>Nomes de instância podem conter ponto, escrito como "\.".</summary>
    private static IEnumerable<string> SplitLabels(string name)
    {
        var label = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (name[i] == '\\' && i + 1 < name.Length)
            {
                label.Append(name[++i]);
            }
            else if (name[i] == '.')
            {
                if (label.Length > 0)
                {
                    yield return label.ToString();
                }

                label.Clear();
            }
            else
            {
                label.Append(name[i]);
            }
        }

        if (label.Length > 0)
        {
            yield return label.ToString();
        }
    }

    private static void ReadRecords(ReadOnlySpan<byte> packet, ref int offset, int count, List<DnsRecord> target)
    {
        for (var i = 0; i < count; i++)
        {
            var name = ReadName(packet, ref offset);
            var type = BinaryPrimitives.ReadUInt16BigEndian(packet[offset..]);
            var dnsClass = BinaryPrimitives.ReadUInt16BigEndian(packet[(offset + 2)..]);
            var ttl = BinaryPrimitives.ReadUInt32BigEndian(packet[(offset + 4)..]);
            var length = BinaryPrimitives.ReadUInt16BigEndian(packet[(offset + 8)..]);
            offset += 10;
            target.Add(new DnsRecord(name, (DnsType)type, ttl, packet.Slice(offset, length).ToArray(), (dnsClass & 0x8000) != 0));
            offset += length;
        }
    }

    private static string ReadName(ReadOnlySpan<byte> packet, ref int offset)
    {
        var name = new StringBuilder();
        var position = offset;
        var jumped = false;
        for (var jumps = 0; jumps < MaxNameJumps;)
        {
            var length = packet[position];
            if (length == 0)
            {
                if (!jumped)
                {
                    offset = position + 1;
                }

                return name.ToString();
            }

            if ((length & 0xC0) == 0xC0)
            {
                var target = ((length & 0x3F) << 8) | packet[position + 1];
                if (!jumped)
                {
                    offset = position + 2;
                }

                jumped = true;
                jumps++;
                position = target;
                continue;
            }

            if (length > MaxLabel || name.Length > 255)
            {
                throw new FormatException("Nome DNS inválido.");
            }

            if (name.Length > 0)
            {
                name.Append('.');
            }

            name.Append(Encoding.UTF8.GetString(packet.Slice(position + 1, length)).Replace(".", "\\.", StringComparison.Ordinal));
            position += length + 1;
        }

        throw new FormatException("Nome DNS com referências demais.");
    }

    private static void WriteUInt16(Stream stream, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        stream.Write(bytes);
    }
}

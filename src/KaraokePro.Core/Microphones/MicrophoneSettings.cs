using KaraokePro.Core.Settings;

namespace KaraokePro.Core.Microphones;

/// <summary>Quanto o som demorou, medido de verdade, entre o computador mandar tocar numa saída e este microfone ouvir.</summary>
/// <param name="TotalMs">Inclui a televisão ou a caixa, o ar e o próprio microfone.</param>
/// <param name="SpreadMs">Quanto variou de um bipe para outro.</param>
public sealed record MeasuredDelay(string OutputId, string OutputName, double TotalMs, double SpreadMs, DateTimeOffset MeasuredAt);

/// <summary>Um microfone em uso: um canal de um dispositivo, com os ajustes e as medidas dele.</summary>
public sealed record MicrophoneProfile
{
    public const double LowestGainDb = -20;
    public const double HighestGainDb = 40;

    public required string Id { get; init; }

    public required string Name { get; init; }

    public required string DeviceId { get; init; }

    /// <summary>Para dizer o que falta quando não está conectado, e reconhecê-lo em outra porta USB.</summary>
    public required string DeviceName { get; init; }

    /// <summary>A partir de zero; um microfone simples usa o primeiro.</summary>
    public int Channel { get; init; }

    public bool Exclusive { get; init; }

    public double GainDb { get; init; }

    /// <summary>A voz sai também nas caixas. Desligado para quem usa mesa de som ou caixa com entrada própria.</summary>
    public bool Monitor { get; init; }

    /// <summary>Volume da voz nas caixas, de 0 a 100.</summary>
    public int Volume { get; init; } = 75;

    /// <summary>De quem é: quando essa pessoa canta, usa este.</summary>
    public long? ParticipantId { get; init; }

    /// <summary>Uma medida por saída de som: trocar a televisão pela caixa muda o atraso.</summary>
    public IReadOnlyList<MeasuredDelay> Delays { get; init; } = [];

    public bool Equals(MicrophoneProfile? other) => other is not null
        && (Id, Name, DeviceId, DeviceName, Channel, Exclusive) == (other.Id, other.Name, other.DeviceId, other.DeviceName, other.Channel, other.Exclusive)
        && (GainDb, Monitor, Volume, ParticipantId) == (other.GainDb, other.Monitor, other.Volume, other.ParticipantId)
        && Delays.SequenceEqual(other.Delays);

    public override int GetHashCode() => HashCode.Combine(Id, DeviceId, Channel);
}

public sealed record MicrophoneSettings : ISettingsSection<MicrophoneSettings>
{
    public const int Most = 8;

    public static string SectionName => "microphones";

    public IReadOnlyList<MicrophoneProfile> Microphones { get; init; } = [];

    public MicrophoneSettings Normalize() => new()
    {
        Microphones = [.. Microphones
            .Where(m => !string.IsNullOrWhiteSpace(m.Id) && !string.IsNullOrWhiteSpace(m.DeviceId))
            .DistinctBy(m => m.Id)
            .Take(Most)
            .Select((m, i) => m with
            {
                Name = Clean(m.Name, 40) ?? $"Microfone {i + 1}",
                DeviceName = Clean(m.DeviceName, 200) ?? "Dispositivo sem nome",
                Channel = Math.Clamp(m.Channel, 0, 63),
                GainDb = double.IsFinite(m.GainDb) ? Math.Clamp(m.GainDb, MicrophoneProfile.LowestGainDb, MicrophoneProfile.HighestGainDb) : 0,
                Volume = Math.Clamp(m.Volume, 0, 100),
                Delays = [.. (m.Delays ?? []).DistinctBy(d => d.OutputId).Take(12)],
            })],
    };

    // Listas são comparadas pelo conteúdo: salvar o mesmo não reabre nada.
    public bool Equals(MicrophoneSettings? other) => other is not null && Microphones.SequenceEqual(other.Microphones);

    public override int GetHashCode() => Microphones.Count;

    private static string? Clean(string? text, int length)
    {
        var clean = text?.Trim();
        return string.IsNullOrEmpty(clean) ? null : clean[..Math.Min(length, clean.Length)];
    }
}

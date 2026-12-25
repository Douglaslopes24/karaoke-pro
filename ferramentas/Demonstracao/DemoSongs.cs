namespace KaraokePro.Tools;

public sealed record DemoSong(string FileName, byte[] Data);

/// <summary>
/// Músicas que acompanham o programa: melodias em domínio público, conferidas com partituras
/// publicadas, e letras em domínio público ou escritas para o Karaokê Pro.
/// </summary>
public static class DemoSongs
{
    private const int Kick = 36;
    private const int Stick = 37;
    private const int Snare = 38;
    private const int ClosedHat = 42;
    private const int OpenHat = 46;
    private const int Crash = 49;
    private const int MuteTriangle = 80;
    private const int OpenTriangle = 81;

    private const string Folk = "Cantiga popular";

    public static IReadOnlyList<DemoSong> All() => [CaiCaiBalao(), MarchaSoldado(), NoiteFeliz(), OdeAAlegria()];

    private static DemoSong CaiCaiBalao()
    {
        const string first = """
            G4:1 Cai, G4:.5 cai, F4:.5 ba- E4:2 lão!
            G4:1 Cai, G4:.5 cai, F4:.5 ba- E4:1.5 lão!
            G4:.5 A- A4:.5 qui G4:.5 na F4:.5 mi- E4:.5 nha D4:1 mão.
            D4:.5 Não E4:.5 cai, F4:1 não! D4:.5 Não E4:.5 cai, F4:1 não! D4:.5 Não E4:.5 cai, F4:1 não!
            G4:.5 Cai A4:.5 na G4:.5 ru- F4:.5 a E4:.5 do D4:.5 sa- C4:2 bão!
            """;
        const string second = """
            G4:1 Cai, G4:.5 cai, F4:.5 ba- E4:2 lão!
            G4:1 Cai, G4:.5 cai, F4:.5 ba- E4:1.5 lão!
            G4:.5 A- A4:.5 qui G4:.5 na F4:.5 mi- E4:.5 nha D4:1 mão.
            D4:.5 Não E4:.5 vou F4:1 lá! D4:.5 Não E4:.5 vou F4:1 lá! D4:.5 Não E4:.5 vou F4:1 lá!
            G4:.5 Te- A4:.5 nho G4:.5 me- F4:.5 do E4:.5 de_a- D4:.5 pa- C4:2 nhar!
            """;
        // O verso tem onze compassos; o décimo segundo é da sanfona.
        const string verse = "D:2 D:2 D:2 D:2 A7:2 A7:2 A7:2 A7:2 A7:2 A7:2 D:2 D:2";

        var song = new Arrangement("Cai, Cai, Balão", Folk, bpm: 96, beatsPerBar: 2);
        song.Instrument("Melodia", 73, 92);
        song.Instrument("Sanfona", 21, 74, pan: 44);
        song.Instrument("Violão", 24, 78, pan: 88);
        song.Instrument("Baixo", 32, 96);

        void Baiao(double beat, double beats, Chord chord)
        {
            song.Play("Baixo", beat, 0.7, chord.BassKey(38), 96);
            song.Play("Baixo", beat + 0.75, 0.7, chord.BassKey(38), 84);
            song.Play("Baixo", beat + 1.5, 0.45, chord.Fifth(33), 88);
            foreach (var at in (double[])[0.5, 1, 1.5])
            {
                foreach (var key in chord.Voicing(57))
                {
                    song.Play("Violão", beat + at, 0.4, key, at == 1 ? 74 : 62);
                }
            }

            foreach (var key in chord.Voicing(62))
            {
                song.Play("Sanfona", beat + 0.02, 0.6, key, 62);
                song.Play("Sanfona", beat + 0.75, 1.1, key, 56);
            }

            // Zabumba e triângulo.
            song.Hit(beat, Kick, 104);
            song.Hit(beat + 0.75, Kick, 92);
            song.Hit(beat + 1.5, Stick, 70);
            for (var i = 0; i < 8; i++)
            {
                song.Hit(beat + (i * 0.25), i % 4 == 2 ? OpenTriangle : MuteTriangle, i % 4 == 2 ? 74 : 50);
            }
        }

        double Accordion(double beat)
        {
            foreach (var (key, beats) in ((int, double)[])[(69, .5), (74, .5), (73, .5), (71, .5), (69, 1), (66, 1), (67, .5), (69, .5), (67, .5), (64, .5), (62, 2)])
            {
                song.Play("Sanfona", beat, beats * 0.92, key + 12, 88);
                beat += beats;
            }

            return beat;
        }

        Accordion(0);
        var at = Arrangement.Chords(0, "D:2 D:2 A7:2 D:2", Baiao);
        for (var round = 0; round < 2; round++)
        {
            foreach (var words in (string[])[first, second])
            {
                song.Sing("Melodia", at, words, transpose: 2);
                at = Arrangement.Chords(at, verse, Baiao);
            }

            if (round == 0)
            {
                Accordion(at);
                at = Arrangement.Chords(at, "D:2 D:2 A7:2 D:2", Baiao);
            }
        }

        End(song, at, Chord.Parse("D"), "Sanfona", "Violão", "Baixo");
        return new DemoSong("Cai, Cai, Balão.kar", song.ToArray());
    }

    private static DemoSong MarchaSoldado()
    {
        const string first = """
            G4:1 Mar- G4:.5 cha, E4:.5 sol- C4:1 da- C4:.5 do,
            E4:.5 ca- G4:.5 be- G4:.5 ça G4:.5 de E4:.5 pa- D4:1.5 pel.
            E4:.5 Se F4:.5 não F4:.5 mar- F4:.5 char D4:.5 di- G4:1 rei- G4:.5 to,
            A4:.5 vai G4:.5 pre- F4:.5 so E4:.5 pro D4:.5 quar- C4:1.5 tel.
            """;
        const string second = """
            G4:.25 O G4:.25 quar- G4:1 tel G4:.5 pe- E4:.5 gou C4:1 fo- C4:.5 go,
            E4:.25 a E4:.25 po- G4:.5 lí- G4:.5 cia G4:.5 deu E4:.5 si- D4:1.5 nal.
            E4:.5 A- F4:.5 co- F4:.5 de,_a- F4:.5 co- D4:.5 de,_a- G4:1 co- G4:.5 de_a
            A4:.5 ban- G4:.5 dei- F4:.5 ra E4:.5 na- D4:.5 cio- C4:1.5 nal!
            """;
        const string verse = "C:2 C:2 C:2 G7:2 G7:2 C:2 G7:2 C:2";

        var song = new Arrangement("Marcha Soldado", Folk, bpm: 108, beatsPerBar: 2);
        song.Instrument("Melodia", 71, 92);
        song.Instrument("Flautim", 72, 84, pan: 90);
        song.Instrument("Trompas", 60, 76, pan: 40);
        song.Instrument("Tuba", 58, 100);

        void March(double beat, double beats, Chord chord)
        {
            song.Play("Tuba", beat, 0.45, chord.BassKey(36), 104);
            song.Play("Tuba", beat + 1, 0.45, chord.Fifth(31), 94);
            foreach (var at in (double[])[0.5, 1.5])
            {
                foreach (var key in chord.Voicing(55))
                {
                    song.Play("Trompas", beat + at, 0.35, key, 72);
                }
            }

            song.Hit(beat, Kick, 104);
            song.Hit(beat + 1, Kick, 92);
            foreach (var (at, velocity) in ((double, int)[])[(0, 62), (.5, 84), (.75, 48), (1, 62), (1.25, 44), (1.5, 88), (1.75, 52)])
            {
                song.Hit(beat + at, Snare, velocity);
            }
        }

        void Piccolo(double beat, params (int Key, double Beats)[] notes)
        {
            foreach (var (key, beats) in notes)
            {
                song.Play("Flautim", beat, beats * 0.88, key, 88);
                beat += beats;
            }
        }

        (int, double)[] tune =
        [
            (79, 1), (79, .5), (76, .5), (72, 1), (72, .5), (76, .5), (79, .5), (79, .5), (79, .5), (76, .5), (74, 1.5), (76, .5),
            (77, .5), (77, .5), (77, .5), (74, .5), (79, 1), (79, .5), (81, .5), (79, .5), (77, .5), (76, .5), (74, .5), (72, 1.5),
        ];

        Piccolo(0, [.. tune[12..]]);
        song.Hit(0, Crash, 80);
        var at = Arrangement.Chords(0, "G7:2 C:2 G7:2 C:2", March);
        for (var round = 0; round < 2; round++)
        {
            song.Sing("Melodia", at, first);
            at = Arrangement.Chords(at, verse, March);
            // "O quar-" entra antes do tempo forte.
            song.Sing("Melodia", at - 0.5, second);
            at = Arrangement.Chords(at, verse, March);
            if (round == 0)
            {
                Piccolo(at, tune);
                at = Arrangement.Chords(at, verse, March);
            }
        }

        End(song, at, Chord.Parse("C"), "Trompas", "Tuba", "Flautim");
        return new DemoSong("Marcha Soldado.kar", song.ToArray());
    }

    private static DemoSong NoiteFeliz()
    {
        const string first = """
            G4:1.5 Noi- A4:.5 te G4:1 fe- E4:3 liz! G4:1.5 Noi- A4:.5 te G4:1 fe- E4:3 liz!
            D5:2 Ó D5:1 Se- B4:3 nhor, C5:2 Deus C5:1 de_a- G4:3 mor,
            A4:2 po- A4:1 bre- C5:1.5 zi- B4:.5 nho A4:1 nas- G4:1.5 ceu A4:.5 em G4:1 Be- E4:3 lém.
            A4:2 Eis A4:1 na C5:1.5 la- B4:.5 pa A4:1 Je- G4:1.5 sus, A4:.5 nos- G4:1 so E4:3 bem.
            D5:2 Dor- D5:1 me_em F5:1.5 paz, D5:.5 ó B4:1 Je- C5:3 sus. E5:2 ~ r:1
            C5:1 Dor- G4:1 me E4:1 em G4:1.5 paz, F4:.5 ó D4:1 Je- C4:5 sus. r:1
            """;
        const string second = """
            G4:1.5 Noi- A4:.5 te G4:1 fe- E4:3 liz! G4:1.5 Noi- A4:.5 te G4:1 fe- E4:3 liz!
            D5:2 Ó D5:1 Je- B4:3 sus, C5:2 Deus C5:1 da G4:3 luz,
            A4:2 quão A4:1 a- C5:1.5 fá- B4:.5 vel A4:1 é G4:1.5 teu A4:.5 co- G4:1 ra- E4:3 ção
            A4:2 que A4:1 qui- C5:1.5 ses- B4:.5 te A4:1 nas- G4:1.5 cer A4:.5 nos- G4:1 so_ir- E4:3 mão
            D5:2 e_a D5:1 nós F5:1.5 to- D5:.5 dos B4:1 sal- C5:3 var, E5:2 ~ r:1
            C5:1 e G4:1 a E4:1 nós G4:1.5 to- F4:.5 dos D4:1 sal- C4:5 var! r:1
            """;
        // Em sol maior: a melodia desce uma quarta e fica entre sol e dó.
        const string verse = "G:3 G:3 G:3 G:3 D7:3 D7:3 G:3 G:3 C:3 C:3 G:3 G:3 C:3 C:3 G:3 G:3 D7:3 D7:3 G:3 Em:3 G:3 D7:3 G:3 G:3";

        var song = new Arrangement("Noite Feliz", "Franz Gruber e Joseph Mohr", bpm: 100, beatsPerBar: 3);
        song.Instrument("Melodia", 73, 88, reverb: 70);
        song.Instrument("Violão", 24, 92, pan: 50, reverb: 60);
        song.Instrument("Cordas", 48, 66, pan: 74, reverb: 80);
        song.Instrument("Celesta", 8, 70, pan: 92, reverb: 80);
        song.Instrument("Baixo", 32, 82);

        void Waltz(double beat, double beats, Chord chord)
        {
            var low = chord.BassKey(43);
            var notes = chord.Voicing(55);
            var walk = new[] { low, notes[0], notes[1], notes[2], notes[1], notes[0] };
            for (var i = 0; i < walk.Length; i++)
            {
                song.Play("Violão", beat + (i * 0.5), i == 0 ? 2.8 : 1.2, walk[i], i == 0 ? 84 : 62);
            }

            song.Play("Baixo", beat, 2.7, chord.BassKey(31), 80);
            foreach (var key in notes)
            {
                song.Play("Cordas", beat, 2.95, key, 58);
            }
        }

        double Bells(double beat)
        {
            foreach (var (key, beats) in ((int, double)[])[(79, 1), (74, 1), (71, 1), (74, 1.5), (72, .5), (69, 1), (67, 5)])
            {
                song.Play("Celesta", beat, beats, key + 12, 74);
                beat += beats;
            }

            return beat;
        }

        Bells(0);
        var at = Arrangement.Chords(0, "G:3 D7:3 G:3 G:3", Waltz);
        song.Sing("Melodia", at, first, transpose: -5);
        at = Arrangement.Chords(at, verse, Waltz);
        Bells(at);
        at = Arrangement.Chords(at, "G:3 D7:3 G:3 G:3", Waltz);
        song.Sing("Melodia", at, second, transpose: -5);
        at = Arrangement.Chords(at, verse, Waltz);
        End(song, at, Chord.Parse("G"), "Violão", "Cordas", "Celesta");
        return new DemoSong("Noite Feliz.kar", song.ToArray());
    }

    /// <summary>O dueto: primeiro as vozes se alternam, depois cantam juntas, cada uma com a sua melodia.</summary>
    private static DemoSong OdeAAlegria()
    {
        const string theme = """
            F#4:1 {0} F#4:1 {1} G4:1 {2} A4:1 {3} A4:1 {4} G4:1 {5} F#4:1 {6} E4:1 {7}
            D4:1 {8} D4:1 {9} E4:1 {10} F#4:1 {11} F#4:1.5 {12} E4:.5 {13} E4:2 {14}
            """;
        const string answer = """
            F#4:1 {0} F#4:1 {1} G4:1 {2} A4:1 {3} A4:1 {4} G4:1 {5} F#4:1 {6} E4:1 {7}
            D4:1 {8} D4:1 {9} E4:1 {10} F#4:1 {11} E4:1.5 {12} D4:.5 {13} D4:2 {14}
            """;
        const string bridge = """
            E4:1 {0} E4:1 {1} F#4:1 {2} D4:1 {3} E4:1 {4} F#4:.5 {5} G4:.5 ~ F#4:1 {6} D4:1 {7}
            E4:1 {8} F#4:.5 {9} G4:.5 ~ F#4:1 {10} E4:1 {11} D4:1 {12} E4:1 {13} A3:2 {14}
            """;
        const string lowTheme = """
            D4:1 {0} D4:1 {1} E4:1 {2} F#4:1 {3} F#4:1 {4} E4:1 {5} D4:1 {6} C#4:1 {7}
            A3:1 {8} A3:1 {9} C#4:1 {10} D4:1 {11} D4:1.5 {12} C#4:.5 {13} C#4:2 {14}
            """;
        const string lowAnswer = """
            D4:1 {0} D4:1 {1} E4:1 {2} F#4:1 {3} F#4:1 {4} E4:1 {5} D4:1 {6} C#4:1 {7}
            A3:1 {8} A3:1 {9} C#4:1 {10} D4:1 {11} C#4:1.5 {12} A3:.5 {13} A3:2 {14}
            """;
        const string lowBridge = """
            C#4:1 {0} C#4:1 {1} D4:1 {2} A3:1 {3} C#4:1 {4} D4:.5 {5} E4:.5 ~ D4:1 {6} A3:1 {7}
            C#4:1 {8} D4:.5 {9} E4:.5 ~ D4:1 {10} C#4:1 {11} B3:1 {12} B3:1 {13} A3:2 {14}
            """;
        const string themeChords = "D:4 D:2 A7:2 Bm:2 D:2 D:2 A7:2";
        const string answerChords = "D:4 D:2 A7:2 Bm:2 D:2 A7:2 D:2";
        const string bridgeChords = "A7:2 D:2 A7:2 D:2 A7:2 Bm:2 E7:2 A7:2";

        var song = new Arrangement("Ode à Alegria", "Ludwig van Beethoven", bpm: 112, beatsPerBar: 4);
        song.Instrument("Voz 1", 73, 90, pan: 48);
        song.Instrument("Voz 2", 71, 88, pan: 80);
        song.Instrument("Piano", 0, 84, pan: 58);
        song.Instrument("Cordas", 48, 62, pan: 76, reverb: 70);
        song.Instrument("Baixo", 33, 94);

        void Pop(double beat, double beats, Chord chord)
        {
            for (var b = 0; b < beats; b++)
            {
                var strong = (beat + b) % 4 is 0 or 2;
                foreach (var key in chord.Voicing(57))
                {
                    song.Play("Piano", beat + b, 0.9, key, strong ? 72 : 62);
                }

                song.Play("Baixo", beat + b, 0.48, chord.BassKey(33), strong ? 98 : 80);
                song.Play("Baixo", beat + b + 0.5, 0.42, chord.BassKey(33), 70);
                song.Hit(beat + b, strong ? Kick : Snare, strong ? 100 : 82);
                song.Hit(beat + b, ClosedHat, 66);
                song.Hit(beat + b + 0.5, ClosedHat, 48);
            }

            foreach (var key in chord.Voicing(62))
            {
                song.Play("Cordas", beat, beats * 0.98, key, 58);
            }
        }

        double Section(double beat, string chords, string? voice1, string? voice2, string words)
        {
            var syllables = words.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (voice1 is not null)
            {
                song.Sing("Voz 1", beat, Fill(voice1, syllables));
            }

            if (voice2 is not null)
            {
                song.Sing("Voz 2", beat, Fill(voice2, syllables), writeWords: voice1 is null);
            }

            return Arrangement.Chords(beat, chords, Pop);
        }

        song.Hit(0, Crash, 84);
        var at = Arrangement.Chords(0, "D:4 A7:2 D:2", Pop);
        at = Section(at, themeChords, theme, null, "Quan- do_a mú- si- ca co- me- ça, nin- guém po- de mais pa- rar;");
        at = Section(at, answerChords, null, answer, "vem che- gan- do mais um pou- co, tem lu- gar pra quem can- tar!");
        at = Section(at, bridgeChords, bridge, null, "U- ma voz cha- ma_a se- gun- da, vão as du- as no re- frão:");
        at = Section(at, answerChords, answer, lowAnswer, "can- ta for- te, can- ta jun- to com a gen- te no sa- lão!");
        song.Hit(at, Crash, 84);
        at = Arrangement.Chords(at, "D:4 A7:2 D:2", Pop);
        at = Section(at, themeChords, theme, lowTheme, "Quem de- sa- fi- nou, sor- ri- a, não faz mal re- co- me- çar;");
        at = Section(at, answerChords, answer, lowAnswer, "ca- da no- ta que se_a- cer- ta faz a noi- te me- lho- rar.");
        at = Section(at, bridgeChords, bridge, lowBridge, "Po- de vir quem é de lon- ge, po- de vir quem é da- qui:");
        at = Section(at, answerChords, answer, lowAnswer, "o que fi- ca des- ta fes- ta é quem can- ta_e quem sor- ri!");
        song.Hit(at, OpenHat, 70);
        End(song, at, Chord.Parse("D"), "Piano", "Cordas", "Baixo");
        return new DemoSong("Ode à Alegria.kar", song.ToArray());
    }

    private static string Fill(string score, string[] syllables) => string.Format(System.Globalization.CultureInfo.InvariantCulture, score, [.. syllables]);

    /// <summary>Um acorde final que fica soando.</summary>
    private static void End(Arrangement song, double beat, Chord chord, params string[] instruments)
    {
        foreach (var instrument in instruments)
        {
            int[] keys = instrument is "Baixo" or "Tuba" ? [chord.BassKey(33)] : chord.Voicing(instrument is "Flautim" or "Celesta" ? 84 : 57);
            foreach (var key in keys)
            {
                song.Play(instrument, beat, 3.6, key, 78);
            }
        }

        song.Hit(beat, Kick, 100);
        song.Hit(beat, Crash, 74);
    }
}

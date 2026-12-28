// Used by build.ps1. Replaces the speech model's general English grammar with an empty one that knows only the app's words.
// The app gives Vosk its own phrase list, so the full grammar would only take up memory.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

public static class SlimModel
{
    const int FstMagic = 2125659606, TableMagic = 2125658996;

    static string Text(BinaryReader r) { return Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32())); }
    static void Text(BinaryWriter w, string s) { byte[] b = Encoding.UTF8.GetBytes(s); w.Write(b.Length); w.Write(b); }

    public static void Write(string from, string to, string[] words)
    {
        var keep = new HashSet<string>(words) { "<eps>", "<s>", "</s>", "#0", "!SIL", "[unk]" };
        var kept = new List<KeyValuePair<string, long>>();
        string name;
        long next;
        using (var r = new BinaryReader(File.OpenRead(from)))
        {
            if (r.ReadInt32() != FstMagic) throw new InvalidDataException("Not an OpenFst file");
            Text(r); Text(r);   // the kind of grammar and its weights
            r.ReadInt32();
            if ((r.ReadInt32() & 1) == 0) throw new InvalidDataException("The grammar has no word list");
            r.ReadBytes(32);    // properties, start, states, arcs
            if (r.ReadInt32() != TableMagic) throw new InvalidDataException("The word list is damaged");
            name = Text(r);
            next = r.ReadInt64();
            for (long left = r.ReadInt64(); left > 0; left--)
            {
                var word = new KeyValuePair<string, long>(Text(r), r.ReadInt64());
                if (keep.Contains(word.Key)) kept.Add(word);
            }
        }
        using (var w = new BinaryWriter(File.Create(to)))
        {
            w.Write(FstMagic);
            Text(w, "vector"); Text(w, "standard");
            w.Write(2); w.Write(2);                             // version, has an output word list
            w.Write(3L); w.Write(0L); w.Write(1L); w.Write(0L); // properties, start, states, arcs
            w.Write(TableMagic);
            Text(w, name);
            w.Write(next); w.Write((long)kept.Count);
            foreach (var word in kept) { Text(w, word.Key); w.Write(word.Value); }
            w.Write(0f); w.Write(0L);                           // the only state: its weight, no arcs
        }
    }
}

using System;
using System.Collections.Generic;

namespace Requestarr.Core.MediaServers
{
    // Two paths, or names in them, that are the same place: an app and a media server can write one letter in two ways
    // ("é" as one sign, or as "e" with its accent after it), and either way in capitals.
    public sealed class SamePath : IEqualityComparer<string>
    {
        public static readonly SamePath Comparer = new();

        public static bool Is(string one, string other) => Comparer.Equals(one, other);

        public static bool IsUnder(string file, string folder) => file.Normalize().StartsWith($"{folder.Normalize()}/", StringComparison.OrdinalIgnoreCase);

        // What a path has after a folder it's under, from its "/" on: counted in folders, as one spelling can be longer.
        public static string Below(string file, string folder) => $"/{string.Join('/', file.Split('/')[folder.Split('/').Length..])}";

        public bool Equals(string x, string y) => string.Equals(x?.Normalize(), y?.Normalize(), StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(string obj) => StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Normalize());
    }
}

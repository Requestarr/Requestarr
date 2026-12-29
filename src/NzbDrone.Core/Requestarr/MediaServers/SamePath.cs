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

        public bool Equals(string x, string y) => string.Equals(x?.Normalize(), y?.Normalize(), StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(string obj) => StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Normalize());
    }
}

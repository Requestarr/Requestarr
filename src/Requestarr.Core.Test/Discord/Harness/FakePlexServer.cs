using System;
using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.MediaServers;

namespace Requestarr.Core.Test.Discord.Harness
{
    // A Plex server: the files it can see, and what its libraries show of them. A scan takes in the files of the folder that
    // aren't there yet and lets go of gone ones, as a real one does.
    public class FakePlexServer : IPlexServerApi
    {
        public const string Tv = "/plex/shows";
        public const string Movies = "/plex/films";
        public const string Music = "/plex/music";

        // The TV library's folders.
        public List<string> TvFolders { get; } = new() { Tv };

        // The files on the server's disk, and whether Plex can play each.
        public Dictionary<string, bool> Disk { get; } = new();

        public List<PlexItem> Items { get; } = new();

        // Which entry each file it took in is under.
        public Dictionary<string, string> Under { get; } = new();

        // What it did, in order: "scan /plex/shows/…", "match 5 tvdb-1", "refresh 5".
        public List<string> Did { get; } = new();

        public bool IsDown { get; set; }
        public bool Busy { get; set; }
        public bool TakesNothing { get; set; }

        // The IDs it can match by, and what each is.
        public Dictionary<string, PlexItem> Known { get; } = new();

        public string Identity(string url) => "server";

        public IReadOnlyList<PlexSection> Sections(string url, string token) => IsDown
            ? throw new MediaServerException("Requestarr couldn't reach Plex")
            : new[]
            {
                new PlexSection("1", "TV", "show") { Folders = TvFolders },
                new PlexSection("2", "Films", "movie") { Folders = new[] { Movies } },
                new PlexSection("3", "Music", "artist") { Folders = new[] { Music } }
            };

        public IReadOnlyList<PlexItem> Find(string url, string token, string section, string name = null) => Items;

        public void Refresh(string url, string token, string itemKey) => Did.Add($"refresh {itemKey}");

        public PlexItem FindFile(string url, string token, PlexSection library, string file) =>
            Under.FirstOrDefault(u => $"/{u.Key}".EndsWith($"/{file}", StringComparison.OrdinalIgnoreCase)).Value is { } key ? Items.Single(i => i.Key == key) : null;

        public IReadOnlyList<PlexFile> Files(string url, string token, PlexItem item) =>
            Under.Where(u => u.Value == item.Key).Select(u => new PlexFile($"{item.Key}-{u.Key.Split('/')[^1]}", u.Key, Disk.GetValueOrDefault(u.Key))).ToList();

        public IReadOnlyList<string> Browse(string url, string token, string folder) =>
            Disk.Keys.Where(f => f.StartsWith($"{folder}/", StringComparison.Ordinal)).Select(f => $"{folder}/{f[(folder.Length + 1)..].Split('/')[0]}").Distinct().ToList();

        public void Scan(string url, string token, string section, string folder)
        {
            Did.Add($"scan {folder}");
            Under.Keys.Where(f => f.StartsWith($"{folder}/", StringComparison.Ordinal) && !Disk.ContainsKey(f)).ToList().ForEach(f => Under.Remove(f));

            foreach (var file in Disk.Keys.Where(f => !TakesNothing && f.StartsWith($"{folder}/", StringComparison.Ordinal) && !Under.ContainsKey(f)))
            {
                Under[file] = Items[0].Key;
            }
        }

        public bool IsBusy(string url, string token) => Busy;

        public void Split(string url, string token, string itemKey)
        {
            Did.Add($"split {itemKey}");
            var item = Items.Single(i => i.Key == itemKey);

            foreach (var file in Under.Where(u => u.Value == itemKey).Select(u => u.Key).Skip(1).ToList())
            {
                Items.Add(item with { Key = $"{itemKey}{Items.Count}" });
                Under[file] = Items[^1].Key;
            }
        }

        public bool MatchTo(string url, string token, string itemKey, string id)
        {
            Did.Add($"match {itemKey} {id}");

            if (!Known.TryGetValue(id, out var match))
            {
                return false;
            }

            Items[Items.FindIndex(i => i.Key == itemKey)] = match with { Key = itemKey };
            return true;
        }
    }
}

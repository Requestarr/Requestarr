using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Requestarr.Core.MediaServers;

namespace Requestarr.Core.Test.Discord.Harness
{
    // A Plex server: the files it can see, and what its libraries show of them. A scan takes in the files of the folder that
    // aren't there yet and lets go of gone ones, as a real one does.
    public class FakePlexServer : IPlexServerApi
    {
        private static readonly Regex Episode = new(@"/Season (?<season>\d+)/.*?e(?<episode>\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public const string Tv = "/plex/shows";
        public const string Movies = "/plex/films";
        public const string Music = "/plex/music";

        // The TV library's folders.
        public List<string> TvFolders { get; } = new() { Tv };

        // Whether the TV library looks its titles up online.
        public bool HasInformation { get; set; } = true;

        // The files on the server's disk, and whether Plex can play each.
        public Dictionary<string, bool> Disk { get; } = new();

        public List<PlexItem> Items { get; } = new();

        // Which entry each file it took in is under.
        public Dictionary<string, string> Under { get; } = new();

        // Files a scan found gone that it still lists: it doesn't empty its trash by itself.
        public HashSet<string> Trash { get; } = new();
        public bool KeepsTrash { get; set; }

        public Dictionary<string, long> Sizes { get; } = new();

        // What it did, in order: "scan /plex/shows/…", "match 5 tvdb-1", "refresh 5".
        public List<string> Did { get; } = new();

        public bool IsDown { get; set; }
        public bool Busy { get; set; }
        public bool TakesNothing { get; set; }

        // The IDs it can match by, and what each is.
        public Dictionary<string, PlexItem> Known { get; } = new();

        public string Identity(string url) => "server";

        public string Owner(string url, string token) => null;

        public IReadOnlyList<PlexSection> Sections(string url, string token) => IsDown
            ? throw new MediaServerException("Requestarr couldn't reach Plex")
            : new[]
            {
                new PlexSection("1", "TV", "show") { Folders = TvFolders, HasInformation = HasInformation },
                new PlexSection("2", "Films", "movie") { Folders = new[] { Movies } },
                new PlexSection("3", "Music", "artist") { Folders = new[] { Music } }
            };

        public IReadOnlyList<PlexItem> Find(string url, string token, string section, string name = null) => Items;

        public void Refresh(string url, string token, string itemKey) => Did.Add($"refresh {itemKey}");

        public void Merge(string url, string token, string itemKey, string otherKey)
        {
            Did.Add($"merge {itemKey} {otherKey}");
            Join(otherKey, itemKey);
        }

        public PlexItem Entry(string url, string token, string itemKey) => Items.Find(i => i.Key == itemKey);

        public IReadOnlyList<PlexItem> WithGuid(string url, string token, PlexSection library, string guid) => Items.Where(i => i.Guid == guid).ToList();

        public IReadOnlyList<PlexEntry> InFolder(string url, string token, PlexSection library, string folderName) =>
            Everything(url, token, library).Where(e => e.Files.Any(f => f.Path.Contains($"/{folderName}/", StringComparison.OrdinalIgnoreCase))).ToList();

        public IReadOnlyList<PlexEntry> Everything(string url, string token, PlexSection library) => Items.Select(i => new PlexEntry(i, Files(url, token, i)))
            .Where(e => e.Files.Any(f => library.Folders.Any(folder => f.Path.StartsWith($"{folder}/", StringComparison.Ordinal)))).ToList();

        public PlexItem FindFile(string url, string token, PlexSection library, string file) =>
            Under.FirstOrDefault(u => $"/{u.Key}".EndsWith($"/{file}", StringComparison.OrdinalIgnoreCase)).Value is { } key ? Items.Single(i => i.Key == key) : null;

        public IReadOnlyList<PlexFile> Files(string url, string token, PlexItem item) =>
            Under.Where(u => u.Value == item.Key).Select(u => FileOf(item.Key, u.Key)).ToList();

        private PlexFile FileOf(string itemKey, string path)
        {
            var episode = Episode.Match(path);

            return new PlexFile($"{itemKey}-{path.Split('/')[^1]}", path, Disk.GetValueOrDefault(path))
            {
                IsGone = Trash.Contains(path),
                Size = Sizes.GetValueOrDefault(path),
                Season = episode.Success ? int.Parse(episode.Groups["season"].Value) : null,
                Number = episode.Success ? int.Parse(episode.Groups["episode"].Value) : null
            };
        }

        // An entry left without a file is gone, as in a real one.
        private void Join(string from, string to)
        {
            Under.Where(u => u.Value == from).Select(u => u.Key).ToList().ForEach(f => Under[f] = to);
            Items.RemoveAll(i => i.Key == from);
        }

        public IReadOnlyList<string> Browse(string url, string token, string folder) =>
            Disk.Keys.Where(f => f.StartsWith($"{folder}/", StringComparison.Ordinal)).Select(f => $"{folder}/{f[(folder.Length + 1)..].Split('/')[0]}").Distinct().ToList();

        public void Scan(string url, string token, string section, string folder)
        {
            Did.Add($"scan {folder}");
            var gone = Under.Where(u => u.Key.StartsWith($"{folder}/", StringComparison.Ordinal) && !Disk.ContainsKey(u.Key)).ToList();

            if (KeepsTrash)
            {
                Trash.UnionWith(gone.Select(g => g.Key));
            }
            else
            {
                gone.ForEach(g => Under.Remove(g.Key));
            }

            foreach (var file in Disk.Keys.Where(f => !TakesNothing && f.StartsWith($"{folder}/", StringComparison.Ordinal) && !Under.ContainsKey(f)))
            {
                Under[file] = Items[0].Key;
            }

            Items.RemoveAll(i => gone.Exists(g => g.Value == i.Key) && !Under.ContainsValue(i.Key));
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

            // One title is one entry: matched to what's there already, it becomes part of that.
            if (Items.Find(i => i.Key != itemKey && i.Guid != null && i.Guid == match.Guid) is { } there)
            {
                Join(itemKey, there.Key);
                return true;
            }

            Items[Items.FindIndex(i => i.Key == itemKey)] = match with { Key = itemKey };
            return true;
        }
    }
}

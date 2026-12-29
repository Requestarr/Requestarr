using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Test.Discord.Harness;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.MediaServers
{
    // What the comparison of an app's titles with Plex finds, and what it leaves alone.
    [TestFixture]
    public class PlexCompareFixture
    {
        private const string Tv = FakePlexServer.Tv;

        private const string DiskAway = "TV: Files Plex had are gone. Is a disk away?";

        private DateTime _now;
        private FakePlexServer _plex;
        private List<KnownTitle> _titles;
        private int _filesRead;

        [SetUp]
        public void OneShowThatIsRight()
        {
            _now = DateTime.UtcNow;
            _plex = new FakePlexServer();
            _titles = new List<KnownTitle>();
            _filesRead = 0;
            Add(1, "Alpha", "Season 1/e1.mkv", "Season 1/e2.mkv");
        }

        // A show Sonarr has, and Plex shows as it should.
        private void Add(int id, string name, params string[] files)
        {
            Know(id, name, _now.AddDays(-1), files);
            _plex.Items.Add(new PlexItem($"{id}", name, 2000, new[] { $"tvdb://{id}" }) { Guid = $"plex://show/{id}" });

            foreach (var path in files.Select(f => $"{Tv}/{name}/{f}"))
            {
                _plex.Disk[path] = true;
                _plex.Sizes[path] = 10;
                _plex.Under[path] = $"{id}";
            }
        }

        private void Know(int id, string name, DateTime added, params string[] files) =>
            _titles.Add(new KnownTitle(4, id, new MediaServerTitle(ContentType.Tv, name, 2000, new[] { $"tvdb://{id}" }), $"/data/tv/{name}", files.Length, files.Length * 10)
            {
                App = "Sonarr",
                Files = () =>
                {
                    _filesRead++;
                    return files.Select(f => new KnownFile($"{name}/{f}", 10, added)).ToList();
                }
            });

        private List<string> Compare() => Problems().Select(p => $"{p.Title}: {p.Problem}").ToList();

        private IReadOnlyList<LibraryProblem> Problems()
        {
            var library = _plex.Sections(null, null)[0];
            var shelf = new PlexShelf(folder => _plex.Browse(null, null, folder), new[] { (library, _plex.Everything(null, null, library)) });

            return new PlexCompare(shelf, "Plex", ContentType.Tv, _now).Compare(_titles);
        }

        [Test]
        public void a_title_that_is_right_is_left_alone_without_reading_its_files()
        {
            Compare().Should().BeEmpty();
            _filesRead.Should().Be(0);
        }

        [Test]
        public void a_missing_title_or_episode_is_found_unless_its_file_just_came_in()
        {
            _plex.Under.Remove($"{Tv}/Alpha/Season 1/e2.mkv");
            Know(2, "Beta", _now.AddDays(-1), "Season 1/S01E01.mkv");
            Know(3, "Gamma", _now.AddMinutes(-5), "Season 1/S01E01.mkv");

            Compare().Should().Equal("Alpha (2000): 1 episode is missing from Plex.", "Beta (2000): Missing from Plex.");
        }

        [Test]
        public void a_missing_episode_is_counted_and_listed()
        {
            Know(2, "Beta", _now.AddDays(-1), "Season 1/S01E01.mkv", "Season 1/S01E05.mkv");
            _plex.Items.Add(new PlexItem("2", "Beta", 2000, new[] { "tvdb://2" }));
            _plex.Under[$"{Tv}/Beta/Season 1/S01E01.mkv"] = "2";
            _plex.Disk[$"{Tv}/Beta/Season 1/S01E01.mkv"] = true;

            Compare().Should().Equal("Beta (2000): 1 episode is missing from Plex.");
        }

        [Test]
        public void a_title_shown_as_another_or_without_details_is_found()
        {
            _plex.Items[0] = new PlexItem("1", "Something Else", 1999, new[] { "tvdb://99" });
            Add(2, "Beta", "Season 1/e1.mkv");
            _plex.Items[1] = _plex.Items[1] with { Ids = Array.Empty<string>(), IsUnmatched = true, Guid = "local://2" };

            Compare().Should().Equal("Alpha (2000): Plex shows the wrong show.", "Beta (2000): Plex shows it without any details.");
        }

        [TestCase(1, "1 episode is under the wrong show.")]
        [TestCase(2, "2 episodes are under the wrong show.")]
        public void episodes_under_another_show_are_found(int count, string problem)
        {
            Add(2, "Beta", "Season 1/e1.mkv", "Season 1/e2.mkv", "Season 1/e3.mkv", "Season 2/e1.mkv");
            _plex.Items.Add(new PlexItem("9", "Something Else", 1999, new[] { "tvdb://99" }));
            Enumerable.Range(2, count).ToList().ForEach(n => _plex.Under[$"{Tv}/Beta/Season 1/e{n}.mkv"] = "9");

            Compare().Should().Equal($"Beta (2000): {problem}");
        }

        [Test]
        public void a_title_there_twice_and_another_shows_entry_left_with_nothing_are_found()
        {
            _plex.Items.Add(_plex.Items[0] with { Key = "8" });
            _plex.Under[$"{Tv}/Alpha/Season 1/e2.mkv"] = "8";
            Add(2, "Beta", "Season 1/e1.mkv");
            _plex.Items.Add(new PlexItem("9", "Something Else", 1999, new[] { "tvdb://99" }));
            _plex.Under[$"{Tv}/Beta/Season 1/old.mkv"] = "9";

            Compare().Should().Equal("Alpha (2000): Plex has it twice.", "Something Else (1999): Plex still lists it, but the file is gone.");
        }

        // A library folder with nothing in it: its disk is away.
        [Test]
        public void what_is_on_a_disk_that_is_away_is_not_gone_and_nothing_is_missing_then()
        {
            _plex.TvFolders.Add("/plex/away");
            _plex.Items.Add(new PlexItem("2", "Beta", 2000, new[] { "tvdb://2" }));
            _plex.Under["/plex/away/Beta/Season 1/e1.mkv"] = "2";
            Know(3, "Gamma", _now.AddDays(-1), "Season 1/e1.mkv");

            Compare().Should().Equal(DiskAway);
        }

        [Test]
        public void an_empty_library_folder_hides_nothing_that_is_missing()
        {
            _plex.TvFolders.Add("/plex/new");
            Know(2, "Beta", _now.AddDays(-1), "Season 1/e1.mkv");

            Compare().Should().Equal("Beta (2000): Missing from Plex.");
        }

        // An app whose folder is in none of Plex's libraries: the admin adds the folder, once for all that's in it.
        [Test]
        public void titles_of_a_folder_plex_does_not_have_are_one_row()
        {
            _titles.Add(_titles[0] with { ItemId = 7, Title = _titles[0].Title with { Title = "Elsewhere", Ids = new[] { "tvdb://7" } }, Folder = "/data/other/Elsewhere", Files = () => new[] { new KnownFile("Elsewhere/e1.mkv", 10, null) } });
            _titles.Add(_titles[1] with { ItemId = 8, Title = _titles[1].Title with { Title = "Further", Ids = new[] { "tvdb://8" } }, Folder = "/data/other/Further" });

            Problems().Single().Should().BeEquivalentTo(new
            {
                Title = "/data/other",
                Problem = "2 shows are missing from Plex.",
                Says = "This folder isn't in any Plex TV library.",
                Plan = "Add /data/other to your Plex TV library.",
                Fix = ProblemFix.None,
                Files = new[] { "Elsewhere", "Further" }
            });
        }

        // Plex has every file of it, from a folder by another name.
        [Test]
        public void a_title_in_plex_from_another_folder_is_not_missing()
        {
            Know(2, "Beta", _now.AddDays(-1), "Season 1/e1.mkv");
            _plex.Items.Add(new PlexItem("2", "Beta", 2000, new[] { "tvdb://2" }));
            _plex.Under[$"{Tv}/Beta (2000)/Season 1/e1.mkv"] = "2";
            _plex.Disk[$"{Tv}/Beta (2000)/Season 1/e1.mkv"] = true;

            Compare().Should().BeEmpty();
        }

        // One disk writes the letter and its accent apart, another as one.
        [Test]
        public void a_name_whose_accents_are_written_another_way_is_the_same()
        {
            Add(2, "C\u00e9u", "Season 1/e1.mkv");
            _titles[1] = _titles[1] with { Folder = "/data/tv/Ce\u0301u", Size = 0, Files = () => new[] { new KnownFile("Ce\u0301u/Season 1/e1.mkv", 10, _now.AddDays(-1)) } };

            Compare().Should().BeEmpty();
        }

        // A library was just made for the app's folder, which Plex can't see into.
        [Test]
        public void a_library_with_nothing_in_it_is_no_reason_to_stop()
        {
            _titles.Clear();
            _plex.Items.Clear();
            _plex.Disk.Clear();
            _plex.Under.Clear();
            _plex.TvFolders.Clear();
            _plex.TvFolders.Add("/plex/tv");
            Know(2, "Beta", _now.AddDays(-1), "Season 1/e1.mkv");

            Problems().Single().Should().BeEquivalentTo(new { Problem = "Missing from Plex.", Says = "Plex can't see its folder.", Plan = "Check that Plex can read /plex/tv/Beta." });
        }

        [TestCase(true, "Plex hasn't scanned its folder.", ProblemFix.Scan, "Have Plex scan its folder.")]
        [TestCase(false, "Plex can't see its folder.", ProblemFix.None, "Check that Plex can read /plex/shows/Beta.")]
        public void why_a_title_is_missing_is_said(bool isOnDisk, string why, ProblemFix fix, string plan)
        {
            Know(2, "Beta", _now.AddDays(-1), "Season 1/e1.mkv");

            if (isOnDisk)
            {
                _plex.Disk[$"{Tv}/Beta/Season 1/e1.mkv"] = true;
            }

            Problems().Single().Should().BeEquivalentTo(new { Problem = "Missing from Plex.", Says = why, Fix = fix, Plan = plan });
        }

        [Test]
        public void what_each_side_says_and_what_fix_will_do_are_in_the_row()
        {
            _plex.Items[0] = new PlexItem("1", "Something Else", 1999, new[] { "tvdb://99" });
            Know(2, "Beta", _now.AddDays(-1), "Season 1/e1.mkv", "Season 1/e2.mkv", "Season 1/e3.mkv");
            _plex.Items.Add(new PlexItem("2", "Beta", 2000, new[] { "tvdb://2" }));
            _plex.Under[$"{Tv}/Beta/Season 1/e1.mkv"] = "2";
            _plex.Disk[$"{Tv}/Beta/Season 1/e1.mkv"] = true;

            Problems().Should().BeEquivalentTo(new object[]
            {
                new { Says = "Sonarr: Alpha (2000). Plex: Something Else (1999).", Plan = "Change Plex to Alpha (2000).", ShownAs = "Something Else (1999)", ShownKey = "1" },
                new { Says = "Sonarr has 3 episodes. Plex has 1.", Plan = "Have Plex scan its folder.", Files = new[] { "Beta/Season 1/e2.mkv", "Beta/Season 1/e3.mkv" } }
            });
        }

        [Test]
        public void a_folder_two_titles_could_have_is_nobodys()
        {
            _plex.Items[0] = new PlexItem("1", "Something Else", 1999, new[] { "tvdb://99" });
            _titles.Add(_titles[0] with { ItemId = 7, Title = _titles[0].Title with { Ids = new[] { "tvdb://7" } }, Folder = "/more/tv/Alpha" });

            Compare().Should().BeEmpty();
        }

        [Test]
        public void a_library_without_online_information_has_nothing_wrong()
        {
            _plex.HasInformation = false;
            _plex.Items[0] = _plex.Items[0] with { Ids = Array.Empty<string>(), IsUnmatched = true };

            Compare().Should().BeEmpty();
        }

        // A library folder made of several disks, one of them away: the others' titles are still there.
        [TestCase(0, 5, false)]
        [TestCase(0, 6, true)]
        [TestCase(500, 20, false)]
        [TestCase(500, 21, true)]
        public void many_titles_gone_at_once_are_on_a_disk_that_is_away(int others, int gone, bool isAway)
        {
            Enumerable.Range(1000, others).ToList().ForEach(id => Add(id, $"Show {id}", "Season 1/e1.mkv"));

            foreach (var id in Enumerable.Range(10, gone))
            {
                _plex.Items.Add(new PlexItem($"{id}", $"Show {id}", 2000, new[] { $"tvdb://{id}" }));
                _plex.Under[$"{Tv}/Show {id}/Season 1/e1.mkv"] = $"{id}";
            }

            Know(2, "Beta", _now.AddDays(-1), "Season 1/e1.mkv");

            var found = Compare();

            if (isAway)
            {
                found.Should().Equal(DiskAway);
            }
            else
            {
                found.Should().HaveCount(gone + 1);
            }
        }

        // The other show's own files are among the many gone, and it wrongly has one of this show's.
        [Test]
        public void an_episode_under_another_show_is_found_while_a_disk_is_away()
        {
            foreach (var id in Enumerable.Range(10, 6))
            {
                _plex.Items.Add(new PlexItem($"{id}", $"Show {id}", 2000, new[] { $"tvdb://{id}" }));
                _plex.Under[$"{Tv}/Show {id}/Season 1/e1.mkv"] = $"{id}";
            }

            _plex.Under[$"{Tv}/Alpha/Season 1/e1.mkv"] = "10";

            Compare().Should().Equal("Alpha (2000): 1 episode is under the wrong show.", DiskAway);
        }

        // An app has another title, without a file yet, whose folder has one that's shown as this title.
        [Test]
        public void a_twin_in_the_folder_of_a_title_without_files_is_not_this_one_twice()
        {
            Add(2, "The Alpha", "Season 1/e1.mkv");
            _plex.Items[1] = _plex.Items[0] with { Key = "2" };
            _titles[1] = _titles[1] with { FileCount = 0 };

            Compare().Should().BeEmpty();
        }

        // Another show's file is wrongly shown as this one: that isn't this one there twice.
        [Test]
        public void a_twin_with_another_titles_files_is_the_others_to_put_right()
        {
            Add(2, "The Alpha", "Season 1/e1.mkv");
            _plex.Items[1] = _plex.Items[0] with { Key = "2" };

            Compare().Should().Equal("The Alpha (2000): Plex shows the wrong show.");
        }

        [Test]
        public void an_edition_that_was_replaced_is_found()
        {
            _plex.Items.Add(_plex.Items[0] with { Key = "8", Edition = "Extended" });
            _plex.Under[$"{Tv}/Alpha/Season 1/old.mkv"] = "8";

            Compare().Should().Equal("Alpha (2000): Plex still lists it, but the file is gone.");
        }

        // Two shows whose folders have one name, in libraries whose own names say nothing.
        [Test]
        public void a_title_whose_folder_cannot_be_told_from_anothers_is_not_missing()
        {
            Know(2, "Beta", _now.AddDays(-1), "Season 1/e1.mkv");
            _titles.Add(_titles[1] with { ItemId = 7, Title = _titles[1].Title with { Ids = new[] { "tvdb://7" } }, Folder = "/data/anime/Beta" });
            _plex.Items.Add(new PlexItem("2", "Beta", 2000, new[] { "tvdb://2" }));
            _plex.Under[$"{Tv}/Beta/Season 1/e1.mkv"] = "2";
            _plex.Disk[$"{Tv}/Beta/Season 1/e1.mkv"] = true;

            Compare().Should().BeEmpty();
        }

        // Another app keeps its titles in a folder named as the library's, which Plex has from the first app.
        [Test]
        public void an_apps_folder_only_named_like_a_library_is_not_in_plex()
        {
            _titles[0] = _titles[0] with { Folder = "/data/shows/Alpha" };
            Know(2, "Beta", _now.AddDays(-1), "Season 1/e1.mkv");
            _titles[1] = _titles[1] with { Folder = "/kids/shows/Beta" };

            Compare().Should().Equal("/kids/shows: 1 show is missing from Plex.");
        }

        // An album made with others is under who made it.
        [TestCase("Alpha & Beta", false, 0)]
        [TestCase("Alpha", true, 1)]
        public void an_artists_album_under_another_artist_is_right(string shown, bool isUnmatched, int found)
        {
            const string Music = FakePlexServer.Music;
            _plex.Items.Clear();
            _plex.Under.Clear();
            _plex.Items.Add(new PlexItem("1", "Alpha", null, new[] { "mbid://1" }));
            _plex.Items.Add(new PlexItem("2", shown, null, isUnmatched ? Array.Empty<string>() : new[] { "mbid://2" }) { IsUnmatched = isUnmatched });
            _plex.Under[$"{Music}/Alpha/One/01.flac"] = "1";
            _plex.Under[$"{Music}/Alpha/Two/01.flac"] = "2";
            _plex.Disk[$"{Music}/Alpha/One/01.flac"] = _plex.Disk[$"{Music}/Alpha/Two/01.flac"] = true;
            var library = _plex.Sections(null, null)[2];
            var shelf = new PlexShelf(folder => _plex.Browse(null, null, folder), new[] { (library, _plex.Everything(null, null, library)) });
            var artist = new KnownTitle(4, 1, new MediaServerTitle(ContentType.Music, "Alpha", null, new[] { "mbid://1" }), "/data/music/Alpha", 2, 20)
            {
                Files = () => new[] { new KnownFile("Alpha/One/01.flac", 10, null), new KnownFile("Alpha/Two/01.flac", 10, null) }
            };

            new PlexCompare(shelf, "Plex", ContentType.Music, _now).Compare(new[] { artist }).Should().HaveCount(found);
        }

        // Everything the artist has is under that name.
        [TestCase("Alpha & Beta", 0)]
        [TestCase("Beta feat. Alpha", 0)]
        [TestCase("Not Alpha", 1)]
        [TestCase("Beta", 1)]
        public void an_artist_who_only_made_albums_with_others_is_right(string shown, int found)
        {
            var file = $"{FakePlexServer.Music}/Alpha/One/01.flac";
            _plex.Items.Clear();
            _plex.Under.Clear();
            _plex.Items.Add(new PlexItem("1", shown, null, new[] { "mbid://2" }));
            _plex.Under[file] = "1";
            _plex.Disk[file] = true;
            var library = _plex.Sections(null, null)[2];
            var shelf = new PlexShelf(folder => _plex.Browse(null, null, folder), new[] { (library, _plex.Everything(null, null, library)) });
            var artist = new KnownTitle(4, 1, new MediaServerTitle(ContentType.Music, "Alpha", null, new[] { "mbid://1" }), "/data/music/Alpha", 1, 10)
            {
                Files = () => new[] { new KnownFile("Alpha/One/01.flac", 10, null) }
            };

            new PlexCompare(shelf, "Plex", ContentType.Music, _now).Compare(new[] { artist }).Should().HaveCount(found);
        }

        [Test]
        public void thousands_of_titles_are_compared_in_no_time()
        {
            foreach (var id in Enumerable.Range(2, 5000))
            {
                Know(id, $"Show {id}", _now.AddDays(-1), "Season 1/e1.mkv", "Season 1/e2.mkv", "Season 1/e3.mkv");
            }

            var library = _plex.Sections(null, null)[0];
            var root = _titles.Select(t => $"{Tv}/{t.FolderName}").ToList();
            var entries = _titles.Select(t => new PlexEntry(new PlexItem($"{t.ItemId}", t.Title.Title, 2000, t.Title.Ids), Enumerable.Range(1, t.FileCount).Select(n => new PlexFile($"{t.ItemId}-{n}", $"{Tv}/{t.FolderName}/Season 1/e{n}.mkv", true) { Size = 10 }).ToList())).ToList();
            var watch = Stopwatch.StartNew();

            new PlexCompare(new PlexShelf(_ => root, new[] { (library, (IReadOnlyList<PlexEntry>)entries) }), "Plex", ContentType.Tv, _now).Compare(_titles).Should().BeEmpty();

            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
            _filesRead.Should().Be(0);
        }
    }
}

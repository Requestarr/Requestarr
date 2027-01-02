using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using FluentValidation.Results;
using NzbDrone.Common.Http;
using NzbDrone.Core.ThingiProvider;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // The provider actions a media server's settings ask for: its sign-in (Servarr's OAuth input runs the first and the
    // last) and its choice of server.
    public static class MediaServerActions
    {
        public const string StartSignIn = "startOAuth";
        public const string FinishSignIn = "getOAuthToken";
        public const string Servers = "getServers";
        public const string Libraries = "getLibraries";
        public const string PlexPass = "getPlexPass";
    }

    // One of a media server's libraries: the server's key for it and its name.
    public record MediaServerLibrary(string Key, string Title);

    // A title as a media server might know it: its kind, name and year, and its IDs elsewhere ("tvdb://81189").
    public record MediaServerTitle(ContentType Type, string Title, int? Year, IReadOnlyList<string> Ids);

    // An account the server is shared with: the share's id, and the account's name and email as the server lists them
    // (either may be empty, as for an invite sent to an email not yet accepted), and the server's keys of the libraries
    // it holds now.
    public record MediaServerShare(string Id, string Username, string Email, IReadOnlyList<string> Libraries = null)
    {
        // The owner's Id while the server says only their name.
        private const string NamelessOwnerId = "owner";

        // It owns the server: it isn't shared with, has every library, and can't be changed or ended. Its Id is its own
        // account's instead of a share's.
        public bool OwnsServer { get; init; }

        // What's known of an account the server gives no name or email for; null for any other. It can't be linked.
        public string Unnamed { get; init; }

        // When its invite was accepted; null while it waits.
        public DateTime? Accepted { get; init; }

        // The server's own ID of the account; null for an invite to an email with none yet.
        public string AccountId { get; init; }

        // Whether they may download from the libraries, as the server says now; null when it doesn't say.
        public bool? Downloads { get; init; }

        // The account as people see it: its name, or the email an invite not accepted yet went to.
        public string Account => string.IsNullOrEmpty(Username) ? Email : Username;

        // Whether this share went to the account a member gave, by its name or its email.
        public bool IsFor(string account) =>
            !string.IsNullOrEmpty(account) &&
            (string.Equals(Username, account, StringComparison.OrdinalIgnoreCase) || string.Equals(Email, account, StringComparison.OrdinalIgnoreCase));

        // Whether it's this link's: by name or email, or by the share itself (its account renamed on the server since). The
        // owner has no share, so theirs is known by the account they had when it was linked. A share the member is moving away
        // from isn't theirs: its account can be linked to someone else.
        public bool IsOf(MediaServerAccount account) =>
            IsFor(account.Username) ||
            (OwnsServer ? Id != NamelessOwnerId && Id == account.OwnerId && account.WasOwner() : Id == account.RemoteShareId && !account.IsMoving());

        // For an owner this account isn't by name: whether it may still be them renamed, because one of the two was only
        // ever known by name. With both IDs known, it's someone else.
        public bool MayBeRenamed(MediaServerAccount account) =>
            account.WasOwner() && (Id == NamelessOwnerId || account.OwnerId == NamelessOwnerId);

        // What the owner's link remembers them by: an ID once known isn't forgotten while the server gives only a name.
        public string IdFor(MediaServerAccount account) =>
            Id == NamelessOwnerId && account.WasOwner() ? account.OwnerId : Id;

        // AccountId: null when only their name is known.
        public static MediaServerShare OwnedBy(string accountId, string username, string email) =>
            new(accountId == null ? NamelessOwnerId : $"{NamelessOwnerId}-{accountId}", username, email) { OwnsServer = true };
    }

    // A media server members are shared libraries on: Plex now, Jellyfin later, as Servarr providers. Everything
    // Requestarr does with one goes through this interface, so the pages and the wording stay the same for each. A
    // failure is a MediaServerException saying why in the admin's words.
    public interface IMediaServer : IProvider
    {
        MediaServerProvider Provider { get; }

        // The libraries that hold any of these, as the admin mapped them.
        IReadOnlyList<MediaServerLibrary> LibrariesFor(IReadOnlyCollection<ContentType> types);

        // Shares exactly these libraries with the member's account on the server, inviting it when it has no share yet
        // (shareId null), or stops sharing when none are given. Given some that the server doesn't know now, it fails and the
        // share stays. Downloads: whether someone invited may download; null for the connection's own default. A share they
        // have keeps its setting. The share's id on the server, null once nothing is shared.
        string Share(string username, string shareId, IReadOnlyCollection<string> libraries, bool? downloads);

        // Takes over a share the server already has (one the admin made outside Requestarr): its libraries become these.
        // Never an invite, and never the end of it: when none of these is on the server, the share is left as it is. The
        // share's id, or null when the server no longer has it.
        string Adopt(string shareId, IReadOnlyCollection<string> libraries);

        // Everyone the server is shared with, as the server lists them. Its owner isn't one of them.
        IReadOnlyList<MediaServerShare> Shares();

        // The same, for what must miss nobody: a failure when any of them can't be read, where Shares lists the rest.
        IReadOnlyList<MediaServerShare> EveryShare();

        // Whether each person's downloads can be turned on and off here.
        bool OffersDownloads { get; }

        // What an admin should know beside those switches; null when there's nothing.
        string DownloadsNote { get; }

        // Lets this person download, or stops it. Nothing else about their share changes.
        void SetDownloads(MediaServerShare share, bool allowed);

        // What a member does in the server's own apps once they accepted their invite, naming the libraries they were given
        // (by the server's keys; none for the steps in general). Null when there's nothing to do.
        MediaServerSetup Setup(IReadOnlyCollection<string> libraries);

        // What members' help says that's only this server's: its own apps and accounts.
        MediaServerOwnHelp OwnHelp { get; }

        // The account that owns the server, whoever is signed in; null when the server doesn't say.
        MediaServerShare Owner();

        // Has the server look at a title's files again. False when it isn't in any of its libraries.
        bool Refresh(MediaServerTitle title);

        // Whether the server shows this title for one of its files, named from the title's own folder down. One with another
        // title's IDs is matched to this one's when mayChange says so of that title; anything else is left as it is.
        MatchState CheckMatch(MediaServerTitle title, string file, Func<MediaServerTitle, bool> mayChange);

        // What it shows for a title now; null when it can't be told. Changes nothing.
        MediaServerLook Look(MediaServerFixOrder title);

        // Looks at a title someone says is missing or wrong, and does the next thing that puts it right.
        MediaServerFixStep Fix(MediaServerFixOrder order);

        // What's wrong with these titles on the server, or with entries there that are none of them. Titles: everything the
        // apps have of this kind.
        IReadOnlyList<LibraryProblem> Compare(ContentType type, IReadOnlyList<KnownTitle> titles);

        // Where an admin's browser opens one of its entries, by its key there.
        string PageOf(string key);

        // Whether it lists a title's editions (cuts) apart, and the admin turned that on.
        bool ShowsEditions { get; }

        // Asks the server again whether it can list them. True when its settings changed with the answer.
        bool CheckEditions();
    }

    // What every media server does, as the media managers' MediaManagerBase: its default settings and its settings typed.
    // Its Implementation is its class name (Plex), its name the same until the admin changes it.
    public abstract class MediaServerBase<TSettings> : IMediaServer
        where TSettings : IProviderConfig, new()
    {
        public string Name => GetType().Name;

        public Type ConfigContract => typeof(TSettings);

        public virtual ProviderMessage Message => null;

        public ProviderDefinition Definition { get; set; }

        public abstract MediaServerProvider Provider { get; }

        public virtual bool ShowsEditions => false;

        public virtual bool CheckEditions() => false;

        public virtual bool OffersDownloads => false;

        public virtual string DownloadsNote => null;

        public virtual void SetDownloads(MediaServerShare share, bool allowed) => throw new NotSupportedException();

        public virtual MediaServerSetup Setup(IReadOnlyCollection<string> libraries) => null;

        public virtual MediaServerOwnHelp OwnHelp => MediaServerOwnHelp.None;

        public IEnumerable<ProviderDefinition> DefaultDefinitions
        {
            get
            {
                yield return new MediaServerDefinition { Name = Name, Implementation = Name, Settings = new TSettings() };
            }
        }

        protected TSettings Settings => (TSettings)Definition.Settings;

        public abstract ValidationResult Test();

        public abstract object RequestAction(string stage, IDictionary<string, string> query);

        public abstract IReadOnlyList<MediaServerLibrary> LibrariesFor(IReadOnlyCollection<ContentType> types);

        public abstract string Share(string username, string shareId, IReadOnlyCollection<string> libraries, bool? downloads);

        public abstract string Adopt(string shareId, IReadOnlyCollection<string> libraries);

        public abstract IReadOnlyList<MediaServerShare> Shares();

        public virtual IReadOnlyList<MediaServerShare> EveryShare() => Shares();

        public abstract MediaServerShare Owner();

        public abstract bool Refresh(MediaServerTitle title);

        public abstract MatchState CheckMatch(MediaServerTitle title, string file, Func<MediaServerTitle, bool> mayChange);

        public abstract MediaServerLook Look(MediaServerFixOrder title);

        public abstract MediaServerFixStep Fix(MediaServerFixOrder order);

        public abstract IReadOnlyList<LibraryProblem> Compare(ContentType type, IReadOnlyList<KnownTitle> titles);

        public abstract string PageOf(string key);

        // A test that failed, under the field it's about.
        protected static ValidationResult Failed(string field, string problem) =>
            new(new[] { new ValidationFailure(field, problem) });

        // A select's choices in the shape Servarr's provider forms read, each with a hint beside its name.
        protected static object Options(IEnumerable<(string Value, string Name, string Hint)> choices) =>
            new { options = choices.Select(c => new { value = c.Value, name = c.Name, hint = c.Hint }).ToList() };
    }

    // A media server or its account service couldn't do what was asked; the message says why, in the admin's words.
    public class MediaServerException : Exception
    {
        public MediaServerException(string message, Exception inner = null)
            : base(message, inner)
        {
        }

        // The server said no to what was asked, which trying again won't change; not that it's away, in trouble or busy.
        public bool IsRefusal => InnerException is HttpException { Response.StatusCode: >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError and not HttpStatusCode.TooManyRequests };
    }

    // An invite refused because the account already has a share, or an invite waiting, that the server doesn't list by the
    // name asked for.
    public class AlreadySharedException : MediaServerException
    {
        public AlreadySharedException(string message, Exception inner = null)
            : base(message, inner)
        {
        }
    }
}

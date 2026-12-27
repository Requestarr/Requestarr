"""A stand-in for an indexer that knows titles by their IDs (the Newznab API) and for a download client (SABnzbd's), in one,
for the checks of what an app does with a release or a download named as another title.

A check offers the releases it wants found, each with the ID an indexer lists it under. Every name is
invented, no real indexer is asked and nothing is downloaded: a download is a copy of one empty video.

    GET  /api?t=caps|search|movie|tvsearch&..     the offered releases of the ID or words asked for (RSS)
    GET  /nzb?name=..                             the NZB a release links to
    POST /client/api?mode=addfile&cat=..          a download, there at once
    GET  /client/api?mode=..                      what an app asks a SABnzbd for
    POST /stand-in/offer                          what's to be found, in place of what was: [{"name", "imdbid", "tmdbid",
                                                  "tvdbid"}]
    POST /stand-in/leave                          a video nobody downloaded, {"name"}: answers with its folder's path

Runs inside a check's own network (docker/test-similar-titles.py), with the test media at /data. Needs Python 3 only.
"""
import json
import os
import re
import shutil
import uuid
from email.utils import formatdate
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from time import time
from urllib.parse import parse_qs, quote, urlparse
from xml.sax.saxutils import escape, quoteattr

PORT = 8080
DOWNLOADS = os.environ.get("DOWNLOADS", "/data/similar-downloads")
VIDEO = f"{DOWNLOADS}/video.mkv"
APP_USER = 1000
# Neither too big for a short film nor too small for a long one, by the apps' own limits.
SIZE_BYTES = 1024 ** 3
# The same at every search: the apps know a blocked release by its date.
PUBLISHED = formatdate(time() - 2 * 60 * 60)
IDS = ("imdbid", "tmdbid", "tvdbid")
# What the apps read of a release's IDs, by the name each has there.
ATTRIBUTES = {"imdbid": "imdb", "tmdbid": "tmdbid", "tvdbid": "tvdbid"}
NEWEST = {"name": "Stand.In.Feature.2001.1080p.WEB-DL.H264-FAKE"}

CAPS = """<?xml version="1.0" encoding="UTF-8"?>
<caps>
  <server title="Stand-in indexer"/>
  <limits max="100" default="100"/>
  <searching>
    <search available="yes" supportedParams="q"/>
    <tv-search available="yes" supportedParams="q,tvdbid,season,ep"/>
    <movie-search available="yes" supportedParams="q,imdbid,tmdbid"/>
  </searching>
  <categories>
    <category id="2000" name="Movies"><subcat id="2040" name="HD"/></category>
    <category id="5000" name="TV"><subcat id="5040" name="HD"/></category>
  </categories>
</caps>"""

NZB = """<?xml version="1.0" encoding="UTF-8"?>
<nzb xmlns="http://www.newzbin.com/DTD/2003/nzb">
  <file poster="stand-in" date="%d" subject=%s>
    <groups><group>alt.binaries.stand-in</group></groups>
    <segments><segment bytes="1" number="1">stand-in@localhost</segment></segments>
  </file>
</nzb>"""

CONFIG = {"config": {
    "misc": {"complete_dir": DOWNLOADS, "enable_tv_sorting": False, "enable_movie_sorting": False, "enable_date_sorting": False, "pre_check": False,
             "tv_categories": [], "movie_categories": [], "date_categories": [], "history_retention": "", "history_retention_option": "all",
             "history_retention_number": 0},
    "categories": [{"order": place, "name": name, "pp": "3", "script": "None", "dir": name, "priority": 0} for place, name in enumerate(("*", "movies", "tv"))],
    "servers": [], "sorters": []}}

offered = []
downloads = {}


def words(text):
    return set(re.findall(r"\w+", text.lower()))


def is_asked_for(release, asked):
    """By the first ID in the search, as an indexer does; by its words when it has none."""
    known = next((name for name in IDS if name in asked), None)
    if known:
        return str(release.get(known, "")).lstrip("t") == asked[known].lstrip("t")
    return words(asked.get("q", "")) <= words(release["name"].replace(".", " "))


def feed(host, category, releases):
    items = ""
    for release in releases:
        name = release["name"]
        link = f"http://{host}/nzb?name={quote(name)}"
        ids = "".join(f'<newznab:attr name="{ATTRIBUTES[known]}" value="{str(release[known]).lstrip("t")}"/>' for known in IDS if known in release)
        items += f"""
    <item>
      <title>{escape(name)}</title>
      <guid isPermaLink="false">{escape(name)}</guid>
      <link>{escape(link)}</link>
      <pubDate>{PUBLISHED}</pubDate>
      <enclosure url={quoteattr(link)} length="{SIZE_BYTES}" type="application/x-nzb"/>
      <newznab:attr name="category" value="{category}"/>
      <newznab:attr name="size" value="{SIZE_BYTES}"/>{ids}
    </item>"""
    return f"""<?xml version="1.0" encoding="UTF-8"?>
<rss version="2.0" xmlns:newznab="http://www.newznab.com/DTD/2010/feeds/attributes/">
  <channel>
    <title>Stand-in indexer</title>{items}
  </channel>
</rss>"""


def in_downloads(path):
    """The path, refused when a name in it leads out of the downloads folder."""
    full = os.path.normpath(path)
    if not full.startswith(f"{DOWNLOADS}/"):
        raise ValueError("outside the downloads folder")
    return full


def put(place, name):
    """A folder with the video in it, both of this name."""
    video = in_downloads(f"{DOWNLOADS}/{place}/{name}/{name}.mkv")
    folder = os.path.dirname(video)
    os.makedirs(folder, exist_ok=True)
    shutil.copy(VIDEO, video)
    # Plex takes two files alike for one that moved.
    with open(video, "ab") as copy:
        copy.write(os.urandom(64))
    for path in (os.path.dirname(folder), folder, video):
        os.chown(path, APP_USER, APP_USER)
    return folder


def release_of(upload):
    """The release's name, from the file name an app sends its NZB under."""
    file_name = upload.partition(b"filename=")[2].partition(b"\r\n")[0].partition(b";")[0]
    return file_name.strip(b' "').removesuffix(b".nzb").decode()


def arrive(name, category):
    """The download of a release, finished and named as the release."""
    done = put(category, name)
    number = f"SABnzbd_nzo_{uuid.uuid4().hex[:8]}"
    downloads[number] = {"nzo_id": number, "name": name, "nzb_name": f"{name}.nzb", "category": category, "status": "Completed", "storage": done,
                         "bytes": SIZE_BYTES, "download_time": 5, "fail_message": ""}
    return number


def client(asked):
    """What an app reads of a SABnzbd: nothing is ever in its queue, every download is in its history."""
    mode = asked.get("mode")
    if mode == "history" and asked.get("name") == "delete":
        downloads.pop(asked.get("value"), None)
        return {"status": True}
    if mode == "history":
        return {"history": {"paused": False, "slots": [d for d in downloads.values() if asked.get("category", "") in ("", d["category"])]}}
    return {"version": {"version": "4.3.3"}, "get_config": CONFIG, "fullstatus": {"status": {"completedir": DOWNLOADS}},
            "queue": {"queue": {"paused": False, "my_home": "", "slots": []}}}.get(mode, {})


class StandIn(BaseHTTPRequestHandler):
    def log_message(self, fmt, *args):
        print(self.command, self.path, flush=True)

    def answer(self, body, content_type="application/xml", status=200):
        data = (body if isinstance(body, str) else json.dumps(body)).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", content_type if isinstance(body, str) else "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def asked(self):
        url = urlparse(self.path)
        return url.path, {key: values[0] for key, values in parse_qs(url.query).items()}

    def do_GET(self):
        path, asked = self.asked()
        if path == "/client/api":
            return self.answer(client(asked))
        if path == "/nzb":
            return self.answer(NZB % (time(), quoteattr(asked.get("name", ""))), "application/x-nzb")
        if path == "/api" and asked.get("t") == "caps":
            return self.answer(CAPS)
        if path == "/api":
            found = [r for r in offered if is_asked_for(r, asked)] if offered else [NEWEST]
            return self.answer(feed(self.headers["Host"], asked.get("cat", "2040").split(",")[0], found))
        return self.answer("", status=404)

    def do_POST(self):
        path, asked = self.asked()
        body = self.rfile.read(int(self.headers.get("Content-Length", 0)))
        if path == "/stand-in/offer":
            offered[:] = json.loads(body)
            return self.answer({})
        if path == "/stand-in/leave":
            return self.answer({"path": put("left", json.loads(body)["name"])})
        if path == "/client/api":
            return self.answer({"status": True, "nzo_ids": [arrive(release_of(body), asked.get("cat", "movies"))]})
        return self.answer("", status=404)


if __name__ == "__main__":
    ThreadingHTTPServer(("0.0.0.0", PORT), StandIn).serve_forever()

"""A stand-in for a Usenet indexer (the Newznab API), for the checks that need Sonarr or Radarr to find releases.

Every release name is invented: the title, then a cut, a quality and the group FAKE. No real indexer
is asked and nothing can be downloaded: the file a release links to is an empty shell of an NZB. The answers are the ones
Sonarr and Radarr read:

    GET /api?t=caps                                    what it can search: words, and a show's season and episode
    GET /api?t=search|movie|tvsearch&q=..&season=..    the releases of the title in q (RSS)
    GET /nzb?name=..                                   the NZB a release links to
    GET /stand-in/searches                             what was searched for, as {"searches": [..]}

TITLES says which cuts a title has releases of; any other title has the standard one alone. Runs inside a check's own
network (docker/test-editions.py). Needs Python 3 only.
"""
import json
import re
from email.utils import formatdate
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from time import time
from urllib.parse import parse_qs, quote, urlparse
from xml.sax.saxutils import escape, quoteattr

PORT = 8080
STANDARD = ""
# By how a search for a title starts (Sonarr leaves out a leading "The"): what its releases call it, and the cuts they name.
TITLES = {
    "blade runner": ("Blade.Runner.1982", [STANDARD, "Directors.Cut", "The.Final.Cut"]),
    "office": ("The.Office.US", [STANDARD, "EXTENDED"]),
    "chernobyl": ("Chernobyl", [STANDARD, "EXTENDED"]),
}
QUALITIES = {"movie": "1080p.BluRay.x264", "tv": "1080p.WEB-DL.x264"}
CATEGORIES = {"movie": 2040, "tv": 5040}
# What an app gets when it asks for the newest releases, which its test of the indexer does: titles nobody has.
NEWEST = {"movie": "Stand In Feature 2001", "tv": "Stand In Series"}
SIZE_BYTES = 6 * 1024 ** 3
# The standard cut's release is the newest, so an app takes it unless something makes it want another.
HOUR_SECONDS = 60 * 60
STANDARD_AGE = 2 * HOUR_SECONDS
CUT_AGE = 14 * 24 * HOUR_SECONDS

CAPS = """<?xml version="1.0" encoding="UTF-8"?>
<caps>
  <server title="Stand-in indexer"/>
  <limits max="100" default="100"/>
  <searching>
    <search available="yes" supportedParams="q"/>
    <tv-search available="yes" supportedParams="q,season,ep"/>
    <movie-search available="yes" supportedParams="q"/>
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

searches = []


def names(kind, words, season, episode):
    """The releases for a search, one for each of the title's cuts: its name and how old it is."""
    searched = re.findall(r"\w+", words)
    known = (about for start, about in TITLES.items() if " ".join(searched).lower().startswith(start))
    title, cuts = next(known, (".".join(searched), [STANDARD]))
    number = ""
    if season:
        number = f"S{int(season):02d}" + (f"E{int(episode):02d}" if episode else "")
    return [(".".join(part for part in (title, number, cut, QUALITIES[kind]) if part) + "-FAKE", CUT_AGE if cut else STANDARD_AGE) for cut in cuts]


def feed(host, kind, releases):
    items = "".join(f"""
    <item>
      <title>{escape(name)}</title>
      <guid isPermaLink="false">{escape(name)}</guid>
      <link>{escape(f"http://{host}/nzb?name={quote(name)}")}</link>
      <pubDate>{formatdate(time() - age)}</pubDate>
      <enclosure url={quoteattr(f"http://{host}/nzb?name={quote(name)}")} length="{SIZE_BYTES}" type="application/x-nzb"/>
      <newznab:attr name="category" value="{CATEGORIES[kind]}"/>
      <newznab:attr name="size" value="{SIZE_BYTES}"/>
    </item>""" for name, age in releases)
    return f"""<?xml version="1.0" encoding="UTF-8"?>
<rss version="2.0" xmlns:newznab="http://www.newznab.com/DTD/2010/feeds/attributes/">
  <channel>
    <title>Stand-in indexer</title>{items}
  </channel>
</rss>"""


class StandIn(BaseHTTPRequestHandler):
    def log_message(self, fmt, *args):
        print(self.path, flush=True)

    def answer(self, body, content_type="application/xml", status=200):
        data = body.encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        url = urlparse(self.path)
        asked = {key: values[0] for key, values in parse_qs(url.query).items()}
        if url.path == "/api" and asked.get("t") == "caps":
            return self.answer(CAPS)
        if url.path == "/api":
            return self.answer(self.search(asked))
        if url.path == "/nzb":
            return self.answer(NZB % (time(), quoteattr(asked.get("name", ""))), "application/x-nzb")
        if url.path == "/stand-in/searches":
            return self.answer(json.dumps({"searches": searches}), "application/json")
        return self.answer("", status=404)

    def search(self, asked):
        is_tv = asked.get("t") == "tvsearch" or asked.get("cat", "").startswith("5")
        kind = "tv" if is_tv else "movie"
        words = asked.get("q")
        if words:
            searches.append(" ".join(part for part in (words, asked.get("season"), asked.get("ep")) if part))
        return feed(self.headers["Host"], kind, names(kind, words or NEWEST[kind], asked.get("season") or ("1" if is_tv else None), asked.get("ep")))


if __name__ == "__main__":
    ThreadingHTTPServer(("0.0.0.0", PORT), StandIn).serve_forever()

# Moving from Plex to Tesserafin

Tesserafin imports, from a Plex Media Server 1.40 or later, what each viewer has done: watched or not, play
count, resume position and last played date, for the owner and for everybody the server is shared with. It
does not copy media files, posters, playlists, collections, ratings or the watchlist. Plex is only read:
both servers can run side by side for as long as you like.

## Before you start

1. Add Tesserafin libraries for the same files Plex serves, and wait for the scan to finish. Your folders
   can stay as they are.
2. Find your Plex token, signed in as the **owner** of the server. Plex explains it in
   [Finding an authentication token](https://support.plex.tv/articles/204059436-finding-an-authentication-token-x-plex-token/):
   in Plex Web, open a film, then **⋯ → Get Info → View XML**. The token is at the end of the address of the
   page that opens, after `X-Plex-Token=`.
3. Tesserafin uses the token only while it reads Plex, keeps it in memory only, and never stores, logs or
   returns it. It opens your whole Plex account, so do not give it to anybody else.

## Connect

In Tesserafin, open **Dashboard → Advanced → Import from Jellyfin or Plex** and choose Plex. Give the
address of the server, such as `http://192.168.1.10:32400`, and the token.

Tesserafin asks Plex for a copy of its database, reads it and deletes it. A large library takes a few minutes.
When Plex cannot be read:

- **Secure connections** set to *Required* in the network settings of Plex refuses plain `http`. *Preferred*, the
  default, accepts it.
- A public address needs `https`. An address of the home network does not.

## Map, review, import, undo

These steps are [the same as for Jellyfin](jellyfin-to-tesserafin.md#2-map): check which account becomes
which, and which folder is which; look at the plan; import; and, if you change your mind, take it all back.

Plex lists the accounts that watched something, and the owner. A viewer who never started anything is
not in the list: create their account under **Dashboard → Users**.

## What is proven

`ci/adoption/rehearse-plex-capture.sh` reads real Plex 1.40.0 and 1.43.6 servers. They have no Plex account,
so a server that belongs to one was not tried yet: [the contract](import-contract.md#evidence-plex) says what is
missing. If the import does not work with yours, please [tell us](https://github.com/tesserafin/tesserafin/issues).

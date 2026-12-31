# Sonarr, Radarr and their like

These applications can tell Tesserafin what they import, rename or delete. The server then reads that
folder again, without waiting for its next scan. Nothing has to be installed.

1. In the dashboard of Tesserafin, open **API Keys** and make a key for each application, which may
   **report changed files**. The key is shown once. It opens nothing else: whoever finds it can make the
   server read a folder again, and that is all.
2. In Sonarr or Radarr, open **Settings → Connect**, add **Webhook** and fill in:

   | Field | Value |
   | --- | --- |
   | Webhook URL | the address of Tesserafin as this application reaches it, then `/Library/Media/Webhook`, as in `http://tesserafin:8096/Library/Media/Webhook` |
   | Method | POST |
   | Username | anything, such as `sonarr` |
   | Password | the key |

3. Choose the events: import, upgrade, rename and deletion. **Test**, then **Save**.

A change appears about a minute after it is reported: the server waits for the folder to settle.

Lidarr has the same form. Another application can send the paths themselves, with the key in the header:

```sh
curl http://tesserafin:8096/Library/Media/Updated \
  -H 'Authorization: MediaBrowser Token="KEY"' -H 'Content-Type: application/json' \
  -d '{"Updates":[{"Path":"/media/series/Some Series"}]}'
```

## Folders with other names

Sonarr in a container may see `/tv` where Tesserafin sees `/media/series`. There is nothing to set: the
server looks for `Some Series` in its libraries. If it finds none, it writes this in its log:

```text
A change was reported in /tv/Some Series, which is in no library
```

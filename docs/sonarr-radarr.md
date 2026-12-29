# Sonarr and Radarr

Sonarr and Radarr can tell Tesserafin what they import, rename or delete. The server then reads the
folder again, without waiting for its next scan. Nothing has to be installed.

Checked on 2026-12-29 with Sonarr 4.0.20 and Radarr 7.1.2: an import in an empty library, and a
deletion. Lidarr and other applications were not tried.

1. In the dashboard of Tesserafin, open **API Keys** and make a key for each application. The key is
   shown once. It opens all that an administrator can do: keep it in these applications only.
2. In Sonarr or Radarr, open **Settings → Connect**, add **Emby / Jellyfin** and fill in:

   | Field | Value |
   | --- | --- |
   | Host, Port | the address of Tesserafin as this application reaches it, and `8096` |
   | API Key | the key |
   | Update Library | on |
   | Send Notifications | off |

3. Choose the events: import, upgrade, rename and deletion. **Test**, then **Save**.

A change appears about a minute after it is reported: the server waits for the folder to settle.

## When nothing appears

Sonarr or Radarr in a container may see `/tv` where Tesserafin sees `/media/series`. The server then
writes this in its log:

```text
A change was reported in /tv/Some Series, which is in no library
```

Give both containers the same folders under the same names, or fill in **Map Paths From** (`/tv`) and
**Map Paths To** (`/media/series`) in the connection.

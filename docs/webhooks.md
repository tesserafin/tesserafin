# Webhooks

The server can tell other applications what happens: it sends a message to the address of each one, as
soon as it happens. An administrator adds them in the dashboard, under **Webhooks**, or with
`POST /Webhooks`. For the lights of a room, follow [the recipe for Home Assistant](home-assistant.md).

## The messages

Every application gets all of them, as `POST` requests with a JSON body, and takes those it wants by `type`.

| `type` | When | `data` |
| --- | --- | --- |
| `playback.started` | Somebody starts something | `user`, `device`, `item`, `positionSeconds` |
| `playback.paused`, `playback.resumed` | They pause, and go on | the same |
| `playback.stopped` | They stop, it ends, or the player is gone | the same, and `finished`: whether it counts as watched |
| `library.added` | The library has something new and has been quiet for a minute | `total`, and `items`: the first 50 |
| `webhook.test` | An administrator tries the address | nothing |

```json
{
  "type": "playback.stopped",
  "timestamp": "2026-12-31T20:15:00.0000000Z",
  "data": {
    "user": { "id": "0f8fad5b-d9cb-469f-a165-70867728950e", "name": "Alice" },
    "device": { "id": "a1b2c3", "name": "Living room TV", "application": "Tesserafin Web" },
    "item": {
      "id": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
      "type": "Episode",
      "name": "Pilot",
      "year": 2024,
      "series": "Some Series",
      "season": 1,
      "episode": 1,
      "durationSeconds": 2640
    },
    "positionSeconds": 2630,
    "finished": true
  }
}
```

`user` is who signed in on the device, whoever watches with them. What is not known is left out, as
`finished` when a tab was closed, and later versions may add fields. A player that finds its connection again
starts again.

## Who sent it

The messages are signed as the [Standard Webhooks](https://www.standardwebhooks.com) say, so their
libraries check them. The key, which starts with `whsec_`, is shown once, when the application is added.

```python
from standardwebhooks import Webhook

message = Webhook(key).verify(body, headers)  # Raises an error if somebody else sent it.
```

Without a library: `webhook-signature` is `v1,` and the HMAC-SHA256, in base64, of
`{webhook-id}.{webhook-timestamp}.{body}`. The key of the HMAC is what follows `whsec_`, decoded from
base64. Refuse a message whose `webhook-timestamp` is more than a few minutes away.

## If the application does not answer

Any answer from 200 to 299 is a yes, and the server reads nothing else of it. It waits 15 seconds. When the
application is away or busy, it tries again after 5 seconds, 30 seconds and 2 minutes, with the same
`webhook-id`. Then it gives up, as it does at once for the other answers. Messages come in order, and none
is more than 5 minutes late: what happened before that is no longer news.

The server does not follow redirections, and forgets what was waiting when it stops.

# Playback progress: started, finished, watched again

What the server records when a user plays an episode or a film, and where a series
continues. Everything here is per user: another user's state and the media files
are never touched.

## Where the viewer stops

| Position when playback stops | Resume position | Played |
| --- | --- | --- |
| before 5 % | none | unchanged |
| from 5 % to 90 % | kept | unchanged |
| after 90 % | none | yes |
| past 5 %, item shorter than 5 minutes | none | yes |

The limits are `MinResumePct`, `MaxResumePct` and `MinResumeDurationSeconds` in
the server configuration. The same rules apply while playing, on each progress
report, so an episode counts as watched as soon as it passes 90 %. Audiobooks use
minutes instead: `MinAudiobookResume` from the start, `MaxAudiobookResume` before
the end.

## Where a series continues

`GET /Shows/NextUp?seriesId=…` answers with one episode, in this order:

1. the most recent episode with a resume position, at that position, even if later
   episodes are already watched;
2. the episode after the one finished most recently;
3. the first episode, when nothing was watched or the last one is finished.

"Most recent" is the date of the last playback, not the highest number: someone
who watches a series again continues in the second viewing.

## Watching again

An episode that is already played stays played. Its date moves only once the
viewer passes the 5 % limit. Opening an old episode for a few seconds therefore
does not send the series back to it.

## The queue

Entries that have played leave the "up next" list of the player. That changes
neither the played state nor the files. The queue is read in pages, follows season
order, and ends after the last episode; it never starts another series.

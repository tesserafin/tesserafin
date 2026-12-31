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

The server decides these limits; they are not settings. The same rules apply while
playing, on each progress report, so an episode counts as watched as soon as it
passes 90 %. Audiobooks use minutes instead: five from the start, five before the end.
A book keeps its place from the first page, and is played once its last page is reached.

## Where a series continues

`GET /Shows/NextUp?seriesId=…` answers with one episode at most, in this order:

1. the most recent episode with a resume position, at that position, even if later
   episodes are already watched;
2. the episode after the one finished most recently;
3. the first episode, when nothing was watched.

It answers with none once the last episode is finished: "Play" then starts the
series again at the first one, and an episode added later is the next one.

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

An episode that is deleted, or withheld from the viewer, while the queue runs leaves
it, and the one after it plays. An episode without the chosen language plays in one
it has; the choice comes back with the next episode that has it.

## The films of a saga

`GET /Movies/{itemId}/Saga` gives the films of the saga of a film, by release date.
It holds only the films the viewer may see, whoever may open the collections, and
answers 204 when fewer than two are left. The saga is the collection that carries the
name the metadata of the film gives.

A language or subtitles chosen in one film are kept for the others, as in a series.
The player offers the next film at the end; it does not start it by itself.

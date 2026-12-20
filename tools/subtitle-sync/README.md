# Checking subtitle sync on Blu-ray MKVs

Run the offline checks from the repository root with .NET 8.

```sh
dotnet run -c Release --project tools/subtitle-sync/Check.csproj
```

The test builds a synthetic Matroska header, chapters and cue index in memory. An HTTP test handler serves partial reads, including an index beyond 4 GiB. It checks both kinds of PGS clear events, timing offsets in both directions, a synchronized control, independent tracks, malformed data and files with embedded text.

## How it works

The Tizen player supplies no dialogue text for picture subtitles. For a finite MKV with subtitles enabled and only PGS tracks, the app checks the same header it already reads for chapters. It can fetch the cue index once, before opening the player, within the existing three-second limit. The supported index size is at most 2 MiB. No picture decoding or OCR is needed.

[Matroska cue positions](https://www.matroska.org/technical/elements.html#CueTrackPositions) use track numbers and segment ticks. The implementation follows Viren070’s [cue reader](https://github.com/Viren070/AIOStreams/blob/da4347984501f7f32ce40e8e7ebaef008dcb1c54/packages/web/src/lib/subtitles/matroska/file.ts#L270-L317), [PGS display and clear logic](https://github.com/Viren070/AIOStreams/blob/da4347984501f7f32ce40e8e7ebaef008dcb1c54/packages/web/src/lib/subtitles/matroska/lines.ts#L41-L86) and [reference selection](https://github.com/Viren070/AIOStreams/blob/da4347984501f7f32ce40e8e7ebaef008dcb1c54/packages/web/src/lib/subtitles/auto-sync.ts#L90-L134). Tracks with nearly identical timing count as one source. The aligner needs at least 60 lines spanning a minute. It starts with up to 100 lines near the playback position. If the sample is too short or ambiguous, it tries up to 800 lines from the same complete index with the same confidence thresholds. Text tracks keep their existing matching path.

A missing or unusable index, an uncertain alignment or a manual adjustment leaves the existing delay alone. This matches dialogue timings across tracks. It cannot detect a common offset shared by every track and the source audio.

### When only the video has cue entries

Some Blu-ray remuxes contain full picture subtitles but only index video keyframes. For episodes, the player can check one other cached AIOStreams Usenet remux listed by the same server at the same resolution. It prefers probed files, then a different subtitle count to avoid duplicate muxes. Indexer listings can have rounded durations and missing codecs. The player allows up to a minute of rounding when choosing a candidate and checks the actual Matroska headers before accepting any timings.

Both files need only PGS subtitles, actual durations within one second and at least four matching chapters. Every timestamp in the less dense video index must have a counterpart within 2 ms, with matching endpoints and irregular spacing across the video. Only then can the other file supply subtitle timings. The player keeps the selected video, chapter list and manual settings.

The optional range requests start in the background when an external track needs sync. They have a separate 12-second deadline and may appear in server traffic history. Changing videos or closing the player cancels the lookup. A late result must still respect the current subtitle selection and manual delay.

The offline checks cover a video-only index, an alternate with more keyframes, recap-length offsets, regular keyframes, mismatching chapters and edits, missing or broken cues, and request limits.

## TV check

Use a synthetic MKV with indexed PGS show and clear events and a visible marker at each cue start. Offer three external WebVTT tracks with the same cue pattern, one aligned and two shifted by ±2 seconds. With automatic sync enabled, compare each line with the marker, switch tracks and return to the first. Check that the selected track keeps a manual override after switching away and back. Verify that chapters still work and that a file without an index remains playable.

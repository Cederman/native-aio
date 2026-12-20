# Checking subtitle sync on Blu-ray MKVs

Run the offline checks from the repository root with .NET 8.

```sh
dotnet run -c Release --project tools/subtitle-sync/Check.csproj
```

The test builds a synthetic Matroska header, chapters and cue index in memory. An HTTP test handler serves partial reads, including an index beyond 4 GiB. It checks both kinds of PGS clear events, timing offsets in both directions, a synchronized control, independent tracks, malformed data and files with embedded text.

## How it works

The Tizen player supplies no dialogue text for picture subtitles. For a finite MKV with subtitles enabled and only PGS tracks, the app checks the same header it already reads for chapters. It can fetch the cue index once, before opening the player, within the existing three-second limit. The reader streams up to 4 MiB through a 64 KiB buffer. It checks BCP 47 before the legacy Matroska language code and honors the hearing-impaired flag. No picture decoding or OCR is needed.

[Matroska cue positions](https://www.matroska.org/technical/elements.html#CueTrackPositions) use track numbers and segment ticks. The implementation follows Viren070’s [cue reader](https://github.com/Viren070/AIOStreams/blob/da4347984501f7f32ce40e8e7ebaef008dcb1c54/packages/web/src/lib/subtitles/matroska/file.ts#L270-L317), [PGS display and clear logic](https://github.com/Viren070/AIOStreams/blob/da4347984501f7f32ce40e8e7ebaef008dcb1c54/packages/web/src/lib/subtitles/matroska/lines.ts#L41-L86) and [reference selection](https://github.com/Viren070/AIOStreams/blob/da4347984501f7f32ce40e8e7ebaef008dcb1c54/packages/web/src/lib/subtitles/auto-sync.ts#L90-L134). Tracks with nearly identical timing count as one source. The aligner needs at least 60 lines spanning a minute. It starts with up to 100 lines near the playback position. If the sample is too short or ambiguous, it tries up to 800 lines from the same complete index with the same confidence thresholds. For a confident match at normal speed and a sufficiently large index, it compares the local result with a 200-line sample. If the two agree within 300 ms, the estimate weights both by sample size and limits the adjustment to 150 ms. Text tracks keep their existing matching path.

Once aligned, a complete picture track can follow a change in timing after an edit or a seek. Every 90 seconds of playback position change, the player checks the in-memory data again. Before changing the delay, samples of up to 100 and 200 lines must both be confident, agree within 300 ms and indicate at least 600 ms of movement. This uses no further network requests.

A missing or unusable index, an uncertain alignment or a manual adjustment leaves the existing delay alone. This matches dialogue timings across tracks. It cannot detect a common offset shared by every track and the source audio.

### When only the video has cue entries

Some Blu-ray remuxes contain full picture subtitles but only index video keyframes. For movies and episodes, the player can check one other cached AIOStreams Usenet remux listed by the same server at the same resolution. It uses the actual selected file’s track count, prefers a different count to avoid duplicate muxes and then favors probed files. Indexer listings can have rounded durations and missing codecs. The player allows up to a minute of rounding when choosing a candidate and checks the actual Matroska headers before accepting any timings.

Both files need exclusively PGS subtitles and at least four matching chapters. Their actual durations must be within one second. A gap of up to three seconds is allowed only if both files end within five seconds after the same final video keyframe. Both endpoints must agree within 2 ms. The shared interval must include at least 120 irregularly spaced keyframes spanning one minute. Every timestamp in the less dense video index within that interval must have a counterpart within 2 ms.

Some remuxes differ only around opening logos or final credits. An unmatched video timestamp is allowed only within the first or last 1% of the video, capped at 60 seconds per end. In that case the reader excludes the affected edge and adds a five-second margin inside the shared interval. It discards any subtitle track with even one cue beyond those bounds. A single disagreement in the interior rejects the entire alternate. The player keeps the selected video, chapter list and manual settings.

The optional range requests start in the background when an external track needs sync. They have a separate 12-second deadline and may appear in server traffic history. Changing videos or closing the player cancels the lookup. A late result must still respect the current subtitle selection and manual delay.

The offline checks cover a video-only index, an alternate with more keyframes, recap-length offsets, regular keyframes, mismatching chapters and edits, differences outside the dialogue, captions that overlap unverified edges, missing or broken cues, language selection, a large index, mid-track timing changes, seeking backwards and request limits.

## TV check

Use a synthetic MKV with indexed PGS show and clear events and a visible marker at each cue start. Offer three external WebVTT tracks with the same cue pattern, one aligned and two shifted by ±2 seconds. With automatic sync enabled, compare each line with the marker, switch tracks and return to the first. Check that the selected track keeps a manual override after switching away and back. Verify that chapters still work and that a file without an index remains playable.

---
title: How to turn MKV into MP4 without losing quality
description: MKV and MP4 often hold the same video in another box. Then it can be copied over in seconds instead of being converted.
date: 2026-12-24
order: 3
group: Guides
picture: copy
---
Don't convert the video, copy it. MKV and MP4 are only boxes. If what is inside fits into an MP4 too, it can be moved over as it is, which takes seconds and changes nothing in the picture.

## When it can be copied

Look at what is in the file, not at its ending:

| Inside the MKV | Into an MP4 |
| --- | --- |
| H.264 or H.265 video | Can be copied |
| AV1 video | Can be copied, but older devices can't play it |
| VP8 video | Has to be converted |
| AAC, MP3, or AC-3 sound | Can be copied |
| Subtitles as text | Are changed to the kind that MP4 has |
| Subtitles as pictures, from a DVD or Blu-ray | Don't fit into an MP4 |

Most recordings from OBS and most downloads have H.264 and AAC inside, so they can be copied.

## With OddConverter

![Three lectures of over 100 MB each are done in seconds](copy)

Drop the files and press **Convert**. OddConverter looks inside each one, copies what fits, and converts only the rest. If the video fits and just the sound does not, only the sound is converted.

The choice **Plays everywhere** also converts video that many devices can't play, such as H.265 or AV1. If you want to keep it untouched, choose **Keep as it is**.

## With FFmpeg

If you like the terminal, this does the same for one file:

```
ffmpeg -i input.mkv -c copy output.mp4
```

It stops with an error if something inside doesn't fit into an MP4.

## Questions

### Why does HandBrake take so long for this?

HandBrake always encodes the video again, even if it would fit as it is. It can copy the sound.

### Is the MP4 smaller?

No, it has nearly the same size, because the same video is inside. To make it smaller, it has to be converted.

## Sources

- [FFmpeg: Stream copy](https://ffmpeg.org/ffmpeg.html#Stream-copy)
- [HandBrake: Copying video](https://github.com/HandBrake/HandBrake/issues/5615)

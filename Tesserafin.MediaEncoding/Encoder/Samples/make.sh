#!/usr/bin/env bash
# Makes the samples that show at start what the graphics card decodes (HardwareTrials.cs): four
# pictures of FFmpeg's own test pattern each. Needs an FFmpeg with the software encoders below.
set -euo pipefail
cd "$(dirname "$0")"

make() { # <name> <pixel format> <encoder and its options...>
    local name=$1 format=$2
    shift 2
    ffmpeg -v error -y -f lavfi -i testsrc2=s=320x240:r=10:d=0.4 -pix_fmt "$format" -c:v "$@" -fflags +bitexact "$name.mkv"
}

hdr='colorprim=bt2020:transfer=smpte2084:colormatrix=bt2020nc:hdr10=1:repeat-headers=1:max-cll=1000,400'
hdr+=':master-display=G(13250,34500)B(7500,3000)R(34000,16000)WP(15635,16450)L(10000000,1)'

make h264 yuv420p libx264 -crf 40
make h264-10 yuv420p10le libx264 -crf 40
make hevc yuv420p libx265 -x265-params log-level=error:crf=40
make hevc-10 yuv420p10le libx265 -x265-params log-level=error:crf=40
make hevc-12 yuv420p12le libx265 -x265-params log-level=error:crf=40
make hevc-422-10 yuv422p10le libx265 -x265-params log-level=error:crf=40
make hevc-444 yuv444p libx265 -x265-params log-level=error:crf=40
make hevc-444-10 yuv444p10le libx265 -x265-params log-level=error:crf=40
make hevc-hdr10 yuv420p10le libx265 -color_primaries bt2020 -color_trc smpte2084 -colorspace bt2020nc \
    -x265-params "log-level=error:crf=40:$hdr"
make vp8 yuv420p libvpx -crf 60 -b:v 50k
make vp9 yuv420p libvpx-vp9 -crf 60 -b:v 0
make vp9-10 yuv420p10le libvpx-vp9 -crf 60 -b:v 0
make av1 yuv420p libsvtav1 -crf 60
make av1-10 yuv420p10le libsvtav1 -crf 60
make mpeg1 yuv420p mpeg1video -r 25 -q:v 31
make mpeg2 yuv420p mpeg2video -q:v 31
make mpeg4 yuv420p mpeg4 -q:v 31

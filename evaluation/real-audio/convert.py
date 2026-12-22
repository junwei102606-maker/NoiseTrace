"""Makes the mono WAV copies the evaluation reads: files/<file> -> files/wav/<id>.wav

Usage: python -I convert.py <folder of catalogue.json>
Needs: pip install numpy soundfile

Nothing is trimmed, filtered, resampled or made louder. Channels are averaged; when they cancel each other out (the average
is more than 6 dB weaker than the louder channel) the louder channel is used instead. 16-bit PCM at the original rate.
Entries with "useChannel" are recordings of a microphone array; only that channel (counted from 1) is used.
Files louder than full scale after decoding (possible with lossy formats) are limited to full scale.
Some recordings are the sound of a short video (.ogv, .webm). Their Vorbis or Opus packets are put into an Ogg file in memory
as they are, because soundfile cannot open videos.
"""
import io
import json
import os
import struct
import sys

import numpy as np
import soundfile as sf

CRC = []
for i in range(256):
    r = i << 24
    for _ in range(8):
        r = ((r << 1) ^ (0x04C11DB7 if r & 0x80000000 else 0)) & 0xFFFFFFFF
    CRC.append(r)


def ogg_page(packets, position, count, flags):
    table = b"".join(b"\xff" * (len(p) // 255) + bytes([len(p) % 255]) for p in packets)
    page = bytearray(struct.pack("<4sBBqIII", b"OggS", 0, flags, position, 1, count, 0) + bytes([len(table)]) + table + b"".join(packets))
    check = 0
    for b in page:
        check = ((check << 8) & 0xFFFFFFFF) ^ CRC[(check >> 24) ^ b]
    page[22:26] = struct.pack("<I", check)
    return bytes(page)


def sound_of_ogg(data):
    """An Ogg file is a mix of pages of several streams; only those of the first sound stream are kept."""
    pages, wanted, at = [], None, 0
    while data[at:at + 4] == b"OggS":
        serial, table = data[at + 14:at + 18], at + 27
        body = table + data[at + 26]
        end = body + sum(data[table:body])
        if wanted is None and data[body:body + 8].startswith((b"\x01vorbis", b"OpusHead")):
            wanted = serial
        if serial == wanted:
            pages.append(data[at:end])
        at = end
    return b"".join(pages)


def webm_number(data, at, keep_marker):
    """A number of variable length, and the place after it."""
    length = 9 - data[at].bit_length()
    value = int.from_bytes(data[at:at + length], "big")
    return value if keep_marker else value - (1 << 7 * length), at + length


def vorbis_headers(private):
    """WebM keeps the three header packets in one piece, with the lengths of the first two in front."""
    lengths, at = [], 1
    for _ in range(2):
        length = 0
        while private[at] == 255:
            length, at = length + 255, at + 1
        lengths.append(length + private[at])
        at += 1
    second, third = at + lengths[0], at + sum(lengths)
    return [private[at:second], private[second:third], private[third:]]


def opus_samples(packet):
    """How many samples at 48 kHz an Opus packet holds, from its first byte."""
    kind, frames = packet[0] >> 3, packet[0] & 3
    if kind > 15:
        one = (120, 240, 480, 960)[kind % 4]
    else:
        one = (480, 960)[kind % 2] if kind > 11 else (480, 960, 1920, 2880)[kind % 4]
    return one * (1 if frames == 0 else 2 if frames < 3 else packet[1] & 63)


def sound_of_webm(data):
    tracks, blocks, cluster, at = [], [], 0, 0
    while at < len(data):
        name, at = webm_number(data, at, True)
        size, at = webm_number(data, at, False)
        if name == 0xAE:  # a track, described by the elements that follow
            tracks.append({})
        if name in (0x18538067, 0x1654AE6B, 0xAE, 0x1F43B675, 0xA0):  # these only hold other elements: look inside
            continue
        body, at = data[at:at + size], at + size
        if name in (0xD7, 0x83, 0x86, 0x63A2) and tracks:  # number, type, codec and codec data of the track
            tracks[-1][name] = body
        elif name == 0xE7:  # time in milliseconds the next blocks count from
            cluster = int.from_bytes(body, "big")
        elif name in (0xA3, 0xA1):
            blocks.append((body, cluster))
    track = next((t for t in tracks if t.get(0x83) == b"\x02"), None)
    if track is None:
        raise ValueError("the video has no sound")
    opus = track[0x86].startswith(b"A_OPUS")
    headers = [track[0x63A2], b"OpusTags" + bytes(8)] if opus else vorbis_headers(track[0x63A2])
    rate = 48000 if opus else struct.unpack("<I", headers[0][12:16])[0]
    packets = []
    for body, start in blocks:
        number, p = webm_number(body, 0, False)
        if number == int.from_bytes(track[0xD7], "big"):
            if body[p + 2] & 6:
                raise ValueError("several packets in one block are not supported")
            packets.append((body[p + 3:], start + struct.unpack(">h", body[p:p + 2])[0]))
    pages = [ogg_page(headers[:1], 0, 0, 2), ogg_page(headers[1:], 0, 1, 0)]
    position, group = 0, []
    for i, (packet, start) in enumerate(packets):
        group.append(packet)
        last = i + 1 == len(packets)
        if opus:
            position += opus_samples(packet)
        else:  # a packet ends where the next one begins; the times are only needed to find the end
            position = max(position, round((start + 20 if last else packets[i + 1][1]) * rate / 1000))
        if last or sum(len(p) // 255 + 1 for p in group + [packets[i + 1][0]]) > 255:
            pages.append(ogg_page(group, position, len(pages), 4 if last else 0))
            group = []
    return b"".join(pages)


def read(path):
    if path.endswith(".webm"):
        with open(path, "rb") as f:
            return sf.read(io.BytesIO(sound_of_webm(f.read())), always_2d=True, dtype="float64")
    with open(path, "rb") as f:
        head = f.read(64)
        if path.endswith(".ogv") or b"fishead" in head:  # some sound files also have a second stream with an index
            return sf.read(io.BytesIO(sound_of_ogg(head + f.read())), always_2d=True, dtype="float64")
    return sf.read(path, always_2d=True, dtype="float64")


def rms(x):
    return float(np.sqrt(np.mean(np.square(x)))) if len(x) else 0.0


def main(folder):
    with open(os.path.join(folder, "catalogue.json"), encoding="utf-8") as f:
        recordings = json.load(f)["recordings"]
    target = os.path.join(folder, "files", "wav")
    os.makedirs(target, exist_ok=True)
    made = missing = 0
    for entry in recordings:
        source = os.path.join(folder, "files", entry["file"])
        wav = os.path.join(target, entry["id"] + ".wav")
        if not os.path.exists(source):
            missing += 1
            continue
        if os.path.exists(wav) and os.path.getmtime(wav) >= os.path.getmtime(source):
            continue
        x, rate = read(source)
        if "useChannel" in entry:
            x = x[:, [entry["useChannel"] - 1]]
        mono = x.mean(axis=1)
        loudest = int(np.argmax([rms(x[:, c]) for c in range(x.shape[1])]))
        if rms(mono) < 0.5 * rms(x[:, loudest]):
            mono = x[:, loudest]
        sf.write(wav, np.clip(mono, -1.0, 32767 / 32768), rate, subtype="PCM_16")
        made += 1
    print(f"{made} WAV copies made, {missing} recordings not downloaded.")


if __name__ == "__main__":
    main(sys.argv[1])

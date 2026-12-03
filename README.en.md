# AI Parking Guard

English · [Tiếng Việt](README.md)

**Turns a small shop's existing cameras into a bike attendant: when a stranger wheels a customer's motorbike away, the counter screen rings.**
Runs on-site on the shop's recorder and an old PC. No cloud, no face recognition.

<p align="center">
  <img src="docs/media/demo-en.gif" width="880" alt="Demo: a customer parks in slot A1 and goes inside, someone else walks the bike out, the counter screen rings and shows the rider next to the person taking the bike">
  <br><sub>The first half is a <b>simulated scene</b> (drawn, not real camera footage). The second half is the <b>real UI</b> (Vietnamese) running on mock data.
  Video: <a href="docs/media/demo-en.mp4">demo-en.mp4</a>.</sub>
</p>

In Vietnam, countless small shops (street restaurants, cafés, corner stores) park customers' motorbikes right out front
but can't afford a parking attendant. Most already have cameras and a recorder that nobody watches. This project gives
those cameras one concrete job: remember who arrived on which bike, and raise an alert when someone else takes it.

> **Status: experimental (pre-alpha).** No long-running production deployments yet. APIs, configuration and the database
> schema will change. Do not use it as your only security measure.

Most design documents are in Vietnamese. Issues and pull requests in English are welcome.

## What it does

- **After hours (MVP-0):** consumes events from the existing recorder (line crossing, intrusion, motion) on the shop's
  opening schedule, coalesces them, rings a counter chime and notifies phones on the same Wi‑Fi.
- **Daytime (MVP-1, in progress):** `apg-vision` reads RTSP, detects motorbikes and people (YOLOX), tracks them
  (ByteTrack), re-identifies people by appearance (OSNet), links each bike to whoever parked it, and alerts when someone
  else wheels it out.
- **Fully on-site:** no cloud required, no video leaves the shop, no face recognition.
- **Shadow mode:** runs silently alongside staff to measure false alarms and misses before alerts are switched on.

Component status: [docs/STATUS.md](docs/STATUS.md) (Vietnamese). Design: [docs/tech/README.md](docs/tech/README.md).

## Architecture

```
Recorder / cameras ──(ISAPI, CGI, ONVIF, RTSP)──▶ apg-edge (.NET 10 Windows service, port 8640)
                                                  ├─ rules R0..R9 + alert manager, SQLite
                                                  ├─ apg-vision (FFmpeg + OpenVINO) for parking cameras
                                                  ├─ web UI (Preact) for owner, staff, installer
                                                  └─ apg-tray: counter chime on Windows
research/  Python: training, INT8 quantization, ONNX export, benchmarks (never runs at the shop)
```

## Try it in 5 minutes, no camera needed

### Option 1: the UI on mock data (1 minute, Node 22 only)

```bash
git clone https://github.com/ttuyen1529/ai-parking-guard-oss.git
cd ai-parking-guard-oss/web
npm ci
npm run dev
```

Open <http://localhost:5173/counter?mock=1>, tap **Bắt đầu trông xe** ("start watching"), then use the **Mô phỏng**
(simulate) panel at the bottom right: **Cảnh báo cứng** (hard alert: stranger takes a bike), **Ngoài giờ** (after-hours
intrusion), **Rút/cắm camera** (camera unplugged), **Chạy thử** (shadow mode). The UI is Vietnamese-first.
Owner pages are at `/owner?mock=1`; pair a staff phone at `/pair?mock=1` with code `123456`.

### Option 2: the full backend with a fake recorder (about 5 minutes, also needs .NET SDK 10)

```bash
dotnet build ApgGuard.slnx
dotnet test ApgGuard.slnx
dotnet run --project tools/FakeNvr -- --urls http://127.0.0.1:8650 &   # fake recorder replaying sample events
dotnet run --project src/Apg.Edge -- --dev
curl -s -X POST localhost:8640/api/v1/auth/bootstrap -H 'Content-Type: application/json' -d '{}'   # owner token
# then POST /api/v1/devices {"vendor":"hikvision","host":"127.0.0.1","http_port":8650,"username":"apg","password":"x"}
```

Web against the real edge: `cd web && npm ci && npm run build`, then start apg-edge with `--Apg:WebRoot=../../web/dist`
(or `npm run dev:edge` while developing).

### Option 3: a real camera

Ezviz walkthrough (Vietnamese): [docs/huong-dan-thu-ezviz.md](docs/huong-dan-thu-ezviz.md).
Models are not in git; see [research/README.md](research/README.md) to download and export them.

The GIF above is rebuilt with `tools/demo/` (see [tools/demo/README.md](tools/demo/README.md)).

## Responsible use and privacy

This software processes images of real people. Installers and shop owners are responsible for complying with local law
(in Vietnam: Decree 13/2023/ND-CP and the 2025 Personal Data Protection Law).

- **Use it only to watch parked vehicles on premises you control**, with clearly visible camera signage.
- **Do not use it** to track specific individuals, monitor employees beyond vehicle safety, film private spaces or public
  areas beyond the shop, or build identity profiles.
- There is **no face recognition**. Appearance features are kept only temporarily, to match a bike with the person who
  parked it while it is in the lot.
- Event snapshots are encrypted (AES-GCM), have a retention limit, support privacy masks, and can be erased (`/data/erase`).
- Alerts are prompts for staff to check. **Never treat the software's output as the sole basis for accusing anyone.**
- Models make mistakes, especially at night, in rain, or with densely parked bikes. Run shadow mode and the
  commissioning checks before relying on alerts.

Contributions that go against these principles (for example face recognition, or sending video to third-party services
by default) will not be accepted.

## Contributing, security, license

- Contributing: [CONTRIBUTING.md](CONTRIBUTING.md). Report vulnerabilities privately: [SECURITY.md](SECURITY.md).
- Source code is licensed under [Apache-2.0](LICENSE). Third-party components and their licenses: [NOTICE](NOTICE).
- Downloadable model weights carry their own terms, some research-only. Read [NOTICE](NOTICE) before commercial use.

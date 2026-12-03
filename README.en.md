# AI Parking Guard

English · [Tiếng Việt](README.md)

Open-source motorbike-watching software for small shops in Vietnam. It runs on hardware the shop already owns
(Hikvision/Dahua recorders, ONVIF cameras, an old Windows PC), uses existing cameras to detect unusual bike departures,
and alerts staff at the counter.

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

## Try it without hardware

Requires .NET SDK 10 (see `global.json`) and Node 22 for the web UI.

```bash
dotnet build ApgGuard.slnx
dotnet test ApgGuard.slnx
dotnet run --project tools/FakeNvr -- --urls http://127.0.0.1:8650 &   # fake recorder
dotnet run --project src/Apg.Edge -- --dev
curl -s -X POST localhost:8640/api/v1/auth/bootstrap -H 'Content-Type: application/json' -d '{}'   # owner token
# then POST /api/v1/devices {"vendor":"hikvision","host":"127.0.0.1","http_port":8650,"username":"apg","password":"x"}
```

Web: `cd web && npm ci && npm run build`, then start apg-edge with `--Apg:WebRoot=../../web/dist`.
Model weights are not in git; see [research/README.md](research/README.md) to download and export them.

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

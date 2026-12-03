# contracts

`openapi.json` sinh từ các record trong `src/Apg.Edge/Api/Contracts.cs` và khai báo `.Produces<T>()` ở `Endpoints.cs`:

```bash
source env.sh
dotnet run --project src/Apg.Edge -- export-openapi
```

CI báo lỗi nếu file này không khớp code. Web sẽ sinh client TypeScript từ file này (`npm run gen:api`, chưa làm).
Khi edge đang chạy, xem bản trực tiếp ở `/api/openapi/v1.json`.

Chưa có: `ws-events.schema.json` cho tin WebSocket (06 mục 6.6).

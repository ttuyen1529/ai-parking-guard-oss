# P0. Kế hoạch khảo sát và kiểm chứng thực địa (6 tuần)

> Ngày: 23/11/2026 · Thời gian: 23/11/2026 – 03/01/2027 · Trạng thái: bản nháp để chạy ngay
> Lý do: bản đánh giá khả thi ngày 23/11/2026 kết luận sản phẩm làm được về kỹ thuật nhưng chưa có bằng chứng nên làm. Ba rủi ro lớn nhất là: người trả tiền không phải người mất xe; ngoài giờ đã có app camera làm miễn phí; cảnh báo ban ngày đến khi xe đã đi. **Việc viết code dừng trong thời gian này**, trừ sửa lỗi và công cụ phục vụ khảo sát (ví dụ chạy pipeline offline trên video quay được).
> Linear (milestone "P0 · Khảo sát phần cứng và nhu cầu"): TUY-99, TUY-100, TUY-101, TUY-102, TUY-103, TUY-104, TUY-105, TUY-143, TUY-156, TUY-157.
> Tài liệu liên quan: [kế hoạch](ai-parking-guard-plan.md) (mục 6 có các tính năng mới cần kiểm chứng), [thiết kế](ai-parking-guard-thiet-ke.md), [kiểm thử và shadow mode](tech/08-kiem-thu-va-shadow-mode.md).

---

## 1. Bốn câu hỏi phải trả lời, theo thứ tự rẻ đến đắt

1. **Ai đau và ai trả tiền?** Chủ quán có thật sự chịu thiệt khi khách mất xe không (đền tiền, mất khách, rắc rối với công an), và có trả tiền thật không.
2. **Phần cứng có sẵn có dùng được không?** Có lấy được luồng camera nhìn thấy bãi xe, và có máy bật suốt giờ cần trông không.
3. **Giá trị nằm ở đâu?** Trong bốn giá trị sau, cái nào chủ quán chọn trả tiền: (a) bảo vệ ngoài giờ, (b) cảnh báo sớm ban ngày khi xe bắt đầu bị dắt đi, (c) răn đe tại chỗ bằng loa, (d) clip bằng chứng khi có tranh chấp.
4. **Kỹ thuật có đạt trên video thật không?** Có bắt được lượt xe rời ban ngày, và có đủ thời gian giữa lúc xe bắt đầu bị dịch đến lúc xe khuất để cảnh báo sớm có ích không.

Không đi tiếp câu sau nếu câu trước rơi vào vùng "Dừng" ở mục 9.

## 2. Giả thuyết cần kiểm

| # | Giả thuyết | Đo bằng | Nguồn |
|---|---|---|---|
| H1 | Chủ quán chịu thiệt thật khi khách mất xe (đã từng đền, mất khách hoặc mất thời gian với công an) | Tỷ lệ chủ quán kể được một sự cố cụ thể trong 24 tháng gần nhất và thiệt hại của họ | Phỏng vấn |
| H2 | Chủ quán sẵn sàng trả trước bằng tiền thật | Số quán đặt cọc | Bậc cam kết, mục 5 |
| H3 | Ít nhất một nửa số quán có camera lấy được luồng thấy bãi xe và một máy bật trong giờ cần trông | Tỷ lệ quán đạt | Phiếu phần cứng, mục 6 |
| H4 | Từ lúc xe bắt đầu bị dịch đến lúc xe ra khỏi tầm can thiệp có đủ 10 giây trở lên | Trung vị và p10 của khoảng thời gian này trên video thật | Video, mục 7 |
| H5 | Số lần "người không phải người gửi" dịch xe hợp lệ mỗi ngày đủ thấp để cảnh báo sớm không ồn | Số lượt/ngày/quán (nhân viên xếp xe, khách dịch xe để lấy xe của mình) | Video, mục 7 |
| H6 | Câu loa trung tính làm người lạ dừng lại mà không làm khách khó chịu | Phản hồi của nhân viên, khách và chủ quán sau 1 tuần thử | Thử răn đe, mục 8 |
| H7 | Tìm và xuất clip bằng đầu ghi hiện tại mất nhiều thời gian hoặc hay thất bại | Thời gian bấm giờ, tỷ lệ thành công | Thử tìm clip, mục 8 |
| H8 | Thợ và đại lý camera chịu bán kèm sản phẩm với mức chia 30–40% | Số thợ đồng ý giới thiệu thử | Phỏng vấn thợ |

## 3. Phỏng vấn ai

Mục tiêu là **22–26 cuộc phỏng vấn chủ quán**, cộng với các nhóm phụ bên dưới. Chọn ở 2 quận nội thành và 1 khu ven đô của thành phố đang ở, để thấy cả vỉa hè đông và mặt tiền rộng.

| Nhóm | Số lượng | Vì sao cần |
|---|---|---|
| A. Cà phê, trà sữa có xe đỗ vỉa hè | 6–7 | Phân khúc gốc, khách ngồi lâu |
| B. Tạp hóa, nhà thuốc mặt tiền mở | 5–6 | Không có "vạch cửa" rõ, kiểm R8 và bán hàng ở quầy trước |
| C. Quán ăn, quán nhậu | 4–5 | Đông giờ cao điểm, xe đỗ 2–3 hàng |
| D. Quản lý vận hành chuỗi nhỏ 5–50 điểm (tiện lợi, nhà thuốc, trà sữa) | 3 | Phân khúc có nỗi đau rõ hơn theo bản đánh giá, ra quyết định cho nhiều điểm |
| E. Chủ nhà trọ, chung cư mini | 3–4 | Xe đỗ qua đêm, chủ nhà chịu trách nhiệm, luật ngoài giờ R0 đúng việc |
| Nhân viên trông xe hoặc đứng quầy | 6–8 (ở các quán trên) | Người dùng thật của cảnh báo; khác người trả tiền |
| Thợ, đại lý lắp camera | 3–4 | Kênh bán, biết rõ phần cứng thực tế ở quán |
| Khách gửi xe (hỏi nhanh 5 phút tại quán) | 8–10 | Khách có kỳ vọng quán giữ xe không, thấy loa phiền hay yên tâm |

**Cách tìm quán:** quán quen trước, rồi nhờ thợ camera giới thiệu khách cũ của họ (vừa có quán vừa có thông tin phần cứng), rồi nhóm Facebook/Zalo của chủ quán trong khu vực. Hẹn ngoài giờ cao điểm (9–11 giờ hoặc 14–16 giờ). Quà cảm ơn khoảng 100–200 nghìn hoặc một món nhỏ, đưa sau buổi nói chuyện và không gắn với câu trả lời.

**Hai người đi cùng nhau nếu được:** một người hỏi, một người ghi chép và làm phiếu phần cứng. Ghi âm chỉ khi chủ quán đồng ý.

## 4. Kịch bản phỏng vấn

Nguyên tắc: hỏi về **những gì đã xảy ra**, không hỏi "anh/chị có mua không". Không giới thiệu sản phẩm cho tới phần F. Một buổi 30–40 phút.

### 4.1 Chủ quán

**A. Bối cảnh (3 phút)**
1. Quán mở mấy giờ, đông nhất lúc nào, mỗi ngày khoảng bao nhiêu xe khách?
2. Xe đỗ ở đâu: vỉa hè, sân, hẻm bên cạnh? Có mấy hàng? Ai xếp xe?
3. Quán có mấy nhân viên mỗi ca? Ai đứng quầy, ai ra ngoài?

**B. Trông xe hiện nay (5 phút)**
4. Hiện quán trông xe thế nào: có người trông, có vé, có biển "tự bảo quản tài sản"?
5. Có thu tiền gửi xe không? Nếu có, bao nhiêu?
6. Lần gần nhất anh/chị phải để ý xe khách là khi nào? Lúc đó anh/chị làm gì?

**C. Sự cố thật (8 phút, phần quan trọng nhất)**
7. Từ trước đến giờ quán đã có vụ mất xe, mất đồ trên xe (mũ, gương, đồ trong cốp), lấy nhầm xe hay xe bị trầy chưa? Kể lại vụ gần nhất.
8. Vụ đó xảy ra lúc mấy giờ, mất bao lâu, ai phát hiện, phát hiện sau bao lâu?
9. Sau đó chuyện gì xảy ra: khách đòi gì, quán đền bao nhiêu, có báo công an không, có mất khách quen không?
10. Anh/chị có mở camera xem lại không? Tìm được đoạn đó mất bao lâu? Có xuất được clip đưa cho công an hoặc khách không?
11. Quán xung quanh có ai bị không? Anh/chị nghe kể thế nào?

**D. Trách nhiệm và đền bù (4 phút)**
12. Nếu khách mất xe ở trước quán, anh/chị nghĩ quán có phải đền không? Đã bao giờ phải đền chưa?
13. Khách có nghĩ quán phải giữ xe cho họ không? Có ai từng cãi nhau về chuyện này chưa?
14. Có tranh chấp nào khác mà một đoạn clip rõ ràng sẽ giải quyết được (lấy nhầm mũ, xe bị va quẹt, khách nói mất đồ)?

**E. Camera và máy móc hiện có (5 phút, làm song song với phiếu phần cứng ở mục 6)**
15. Ai lắp camera? Anh/chị có số của thợ không? Mật khẩu đầu ghi ai giữ?
16. Anh/chị xem camera bằng gì (app điện thoại, màn hình ở quầy)? Có bật thông báo của app không? Thông báo có hay báo nhầm không, có tắt đi chưa?
17. Lúc đóng cửa có tắt cầu dao, tắt máy tính, tắt đầu ghi không?
18. Camera có loa hoặc nói chuyện hai chiều được không? Đã bao giờ dùng chưa?

**F. Phản ứng với bốn giá trị (7 phút)**

Cho xem bốn thẻ giấy, mỗi thẻ một câu và một ảnh minh họa, không có giá:

- **Thẻ 1, ngoài giờ:** "Đêm có người vào khu để xe, điện thoại anh/chị kêu kèm ảnh."
- **Thẻ 2, cảnh báo sớm:** "Ban ngày, khi một xe bắt đầu bị dắt đi bởi người không phải người đã gửi xe, quầy kêu ngay, trước khi xe ra tới đường."
- **Thẻ 3, răn đe tại chỗ:** "Loa ở camera hoặc ở quầy phát câu 'Xe đang được camera ghi hình, mời anh/chị liên hệ quầy trước khi lấy xe' khi nhân viên bấm, hoặc tự phát khi có dấu hiệu rõ."
- **Thẻ 4, clip bằng chứng:** "Mỗi lượt xe đến và đi có sẵn ảnh và clip ngắn, tìm theo giờ hoặc vị trí, xuất ra một file để đưa công an hoặc khách khi có tranh chấp."

19. Xếp bốn thẻ theo thứ tự anh/chị muốn có nhất. Vì sao thẻ đầu tiên?
20. Thẻ nào anh/chị thấy không cần, hoặc sẽ làm phiền quán?
21. Với thẻ 3: anh/chị có ngại khách quen nghe loa không? Muốn tự bấm hay để máy tự phát?

**G. Giá (5 phút)** — hỏi cho thẻ đứng đầu, rồi cho gói gồm cả bốn:

22. Ở mức giá nào một năm anh/chị thấy **rẻ đến mức nghi ngờ** nó không chạy được?
23. Ở mức nào thấy **rẻ, đáng tiền**?
24. Ở mức nào thấy **đắt nhưng vẫn cân nhắc**?
25. Ở mức nào thấy **đắt quá, không mua**?
26. Anh/chị thích trả kiểu nào: phí lắp một lần cộng phí tháng, hay trả trước một năm?

Sau đó đưa ra đề nghị đặt cọc ở mục 5. Kết thúc bằng: "Anh/chị biết quán nào khác hay bị mất xe không?" để có thêm đầu mối.

### 4.2 Nhân viên (10 phút, không có chủ quán đứng cạnh nếu được)

1. Một ca anh/chị ra ngoài trông xe hoặc xếp xe mấy lần?
2. Khi quầy đông, ai để ý xe? Có lúc nào không ai để ý không?
3. Nếu quầy kêu "xe đang bị dắt đi", anh/chị có ra kịp không? Có dám ra hỏi người lạ không?
4. Bao nhiêu lần kêu nhầm một ngày thì anh/chị sẽ bắt đầu bỏ qua?
5. Anh/chị muốn tự bấm loa, hay để máy tự phát?

### 4.3 Thợ, đại lý camera (20 phút)

1. Tháng anh lắp cho bao nhiêu quán nhỏ? Hãng và đời đầu ghi nào phổ biến nhất? Bao nhiêu phần trăm là camera Wi-Fi cloud (Imou, Ezviz) không có đầu ghi?
2. Khách có hay gọi lại vì mất xe hoặc cần trích clip không? Mỗi lần trích clip anh tính tiền không?
3. Khách nhỏ chịu chi thêm bao nhiêu cho một tính năng "trông xe"?
4. Nếu được chia 30–40% doanh thu năm đầu, anh có giới thiệu thử cho 3 khách không? Anh cần gì để bán (tờ rơi, bản demo, tài khoản thử)?
5. Lắp và cấu hình một quán thường mất bao lâu, chi phí đi lại bao nhiêu?

### 4.4 Khách gửi xe (5 phút, hỏi ngay tại quán khi chủ quán đồng ý)

1. Anh/chị có nghĩ quán phải giữ xe cho mình không?
2. Nếu nghe loa "Xe đang được camera ghi hình, mời liên hệ quầy" lúc lấy xe, anh/chị thấy yên tâm hay khó chịu?
3. Đã bao giờ mất đồ hoặc mất xe khi đi quán chưa? Lúc đó làm gì?

### 4.5 Ghi chép sau mỗi buổi

Trong vòng 2 giờ sau buổi phỏng vấn, điền một dòng vào bảng tổng hợp: nhóm, quận, số xe/ngày, có sự cố trong 24 tháng (có/không, thiệt hại), ai chịu thiệt, xếp hạng bốn thẻ, bốn mức giá, bậc cam kết đạt được, câu nói đáng nhớ nguyên văn.

## 5. Kiểm tra sẵn sàng trả tiền

Lời nói "chắc là có mua" **không được tính**. Chỉ tính các bậc cam kết sau:

| Bậc | Cam kết | Ý nghĩa |
|---|---|---|
| 0 | Khen ý tưởng | Không tính |
| 1 | Cho số điện thoại, đồng ý gọi lại khi có bản thử | Rất yếu |
| 2 | Đồng ý cho quay video 1 tuần và ký thỏa thuận | Cam kết thời gian và dữ liệu |
| 3 | **Đặt cọc 200–300 nghìn**, hoàn lại đủ nếu sau 1 tháng dùng thử không muốn dùng tiếp | Cam kết tiền, tín hiệu chính |
| 4 | Trả trước gói năm với giá ưu đãi cho quán thử đầu tiên | Tín hiệu mạnh nhất |

**Thử ba mức giá.** Chia quán ngẫu nhiên theo thứ tự hẹn thành ba nhóm, mỗi nhóm nghe một mức giá cho gói năm (đã gồm phí lắp 500 nghìn):

| Nhóm | Phí lắp | Gói năm trả trước | Tương đương mỗi tháng |
|---|---|---|---|
| Giá thấp | 500 nghìn | 900 nghìn | khoảng 75 nghìn |
| Giá giữa | 500 nghìn | 1,5 triệu | khoảng 125 nghìn |
| Giá cao | 500 nghìn | 2,4 triệu | khoảng 200 nghìn |

So sánh tỷ lệ đặt cọc giữa ba nhóm. Với 22–26 quán, mỗi nhóm chỉ khoảng 8 quán, nên kết quả chỉ để thấy hướng, không phải con số chắc chắn. Với chuỗi (nhóm D), đề nghị một gói thử cho 3–5 điểm và hỏi ai duyệt ngân sách.

**Quy tắc khi nhận cọc:** ghi biên nhận có ngày hoàn tiền, nói rõ đây là sản phẩm đang thử, không phải dịch vụ giữ xe và không có bồi thường. Nếu dự án dừng, hoàn cọc trong 7 ngày.

## 6. Khảo sát phần cứng tại quán

Dùng phiếu của TUY-99 (thử ở 2 quán đầu, chỉnh lại rồi mới dùng đại trà). Ngoài các mục đã có trong TUY-99, ghi thêm:

| Mục | Ghi gì | Phục vụ |
|---|---|---|
| Luồng camera | Lấy được RTSP/ONVIF tại chỗ bằng laptop không (dùng bản dò của apg hoặc ONVIF Device Manager), qua đầu ghi hay trực tiếp | H3 |
| Máy bật trong giờ trông | PC/laptop nào bật suốt giờ mở cửa; có tắt cầu dao khi đóng cửa không | H3 |
| Ảnh khung hình | Chụp một khung hình từ mỗi camera nhìn thấy bãi xe, cửa, quầy | Chọn quán pilot, ước lượng độ phủ |
| Khoảng trước vạch ra | Camera có thấy đoạn 3–8 m từ chỗ đỗ ra tới lòng đường không; có thể đặt vạch ra xa hơn chỗ đỗ bao nhiêu mét | Cảnh báo sớm (H4) |
| Loa và còi | Camera nào có loa, còi, đèn, nói chuyện hai chiều; PC quầy có loa hướng ra ngoài được không | Răn đe tại chỗ (H6) |
| Tìm clip | Nhờ chủ quán hoặc nhân viên tìm đoạn video một lượt xe rời bất kỳ hôm qua, bấm giờ; xuất được file không | Clip bằng chứng (H7) |
| Đầu ghi tự cấu hình được không | Theo TUY-156 (OB-1) | Onboarding |

Kết quả tổng hợp vào **ma trận tương thích** (TUY-100): mỗi quán một dòng, cột là các mục trên và kết luận "dùng được ngay / dùng được nếu thêm thiết bị / không dùng được".

## 7. Dữ liệu video thật

**Ở đâu:** 3–5 quán pilot chọn từ các quán đạt bậc cam kết 2 trở lên, phủ ít nhất một quán mặt tiền mở (nhóm B) và một quán có xe đỗ 2–3 hàng (nhóm A hoặc C). Nếu có nhà trọ đồng ý, thêm một điểm để quay ban đêm.

**Điều kiện trước khi quay:** thỏa thuận viết tay với chủ quán (mục đích, thời gian lưu, ai được xem, xóa khi nào), biển thông báo ở khu để xe, chỉ quay vùng để xe và cửa, không quay khu vực riêng tư. Dữ liệu lưu trên ổ mã hóa, không đưa lên dịch vụ cloud ở nước ngoài, xóa khi kết thúc dự án hoặc khi chủ quán yêu cầu. Rà lại với luật sư ở mục 10 trước buổi quay đầu tiên.

**Quay gì:**

- Mỗi quán 7 ngày liên tục, sub stream cho mọi camera liên quan, thêm main stream của camera bãi xe nếu đầu ghi cho phép. Ít nhất 50 giờ có hoạt động trên toàn bộ pilot, gồm cả giờ cao điểm, chiều tối và đêm (hồng ngoại).
- Ảnh tĩnh nhiều giờ của camera bãi xe, kèm 4 điểm mặt đất chấm tay và 2 khoảng cách đo thật (TUY-157).
- 20+ kịch bản dàn dựng có kiểm soát với người quen (TUY-103): dắt bộ ra xa, nổ máy đi ngay, hai người phối hợp, người lạ đứng gần xe, nhân viên xếp xe, người nhà lấy hộ. Mỗi kịch bản chạy một lần có loa phát và một lần không, để xem loa có làm người diễn ngừng lại không (chỉ là gợi ý, vì người diễn biết trước).

**Gán nhãn gì** (TUY-102):

| Nhãn | Dùng cho |
|---|---|
| Mỗi lượt đến và rời: thời điểm, ô đỗ, ánh sáng (ngày/hồng ngoại/thiếu sáng) | Đo detector và slot engine |
| Người lấy xe là ai: người đã gửi / nhân viên / người khác có quan hệ (người nhà, bạn đi cùng) / không rõ | H5, ngưỡng R1 |
| `t_move`: lúc xe bắt đầu bị dịch; `t_exit_line`: lúc vượt vạch ra hiện tại; `t_gone`: lúc xe ra khỏi tầm can thiệp (khuất hoặc đã lên đường và tăng tốc) | H4, đặt vạch ra |
| Lượt nhân viên xếp xe và lượt khách dịch xe người khác để lấy xe mình | H5, tỷ lệ báo giả của cảnh báo sớm |
| Lượt có người ra qua cửa ngay trước đó | R8 |

Mục tiêu: **ít nhất 300 lượt rời có nhãn** (100 lượt mỗi quán ở ít nhất 3 quán) và 20+ kịch bản dàn dựng.

**Chạy offline:** trong tuần 5, chạy pipeline hiện có (detector, slot engine, departure detector) trên video đã quay để đo tỷ lệ bắt lượt rời ban ngày, trước và sau khi fine-tune. Đây là việc code duy nhất được làm trong P0.

## 8. Thử nghiệm nhẹ, chưa cần AI

Ba thử nghiệm sau rẻ, làm được ngay ở 2–3 quán pilot, và trả lời câu hỏi giá trị trước khi viết code:

1. **Cảnh báo sớm bằng người thật (Wizard of Oz).** Trong 2–3 buổi cao điểm, một người trong nhóm ngồi xem camera trực tiếp. Khi thấy xe bắt đầu bị dắt bởi người không phải người gửi, người đó bấm gửi một tin báo tới điện thoại hoặc màn hình ở quầy. Ghi lại: nhân viên có thấy tin không, mất bao lâu để nhìn ra, có ra kịp trước khi xe lên đường không, và có thấy phiền không. Nếu ngay cả người xem trực tiếp cũng không kịp, AI cũng sẽ không kịp.
2. **Răn đe bằng loa.** Một tuần, dán biển "Khu để xe có camera ghi hình" và để nhân viên bấm phát câu loa trung tính (qua loa camera nếu có, hoặc loa bluetooth đặt ở cửa) khi thấy người lạ ở khu để xe. Cuối tuần hỏi chủ quán, nhân viên và 3–5 khách: có muốn giữ không, có ai khó chịu không, bấm bao nhiêu lần.
3. **Tìm clip.** Như mục 6: chọn ngẫu nhiên 3 lượt xe rời hôm qua, nhờ người ở quán tìm và xuất clip bằng đầu ghi hoặc app hiện có, bấm giờ từng lần.

## 9. Tiêu chí đi tiếp, đổi hướng hoặc dừng

Đánh giá ở hai cổng: **cổng 1 ngày 20/12/2026** (nhu cầu và phần cứng) và **cổng 2 ngày 03/01/2027** (giá trị và kỹ thuật).

| Cổng | Chỉ số | Đi tiếp | Đổi hướng | Dừng |
|---|---|---|---|---|
| 1 | Số quán đặt cọc (bậc 3 trở lên) | ≥ 5 | 3–4: dồn sức vào phân khúc có cọc (chuỗi nhỏ hoặc nhà trọ) | < 3 |
| 1 | Chủ quán có sự cố và chịu thiệt trong 24 tháng (H1) | ≥ 50% | 25–50%: bán theo hướng clip bằng chứng và răn đe, bỏ lời hứa "trông xe" | < 25% |
| 1 | Quán có luồng thấy bãi xe và máy bật trong giờ trông (H3) | ≥ 50% | 30–50%: bán kèm thiết bị dự phòng | < 30%: bỏ hướng "phần cứng có sẵn" |
| 1 | Thợ camera đồng ý giới thiệu thử (H8) | ≥ 2 thợ | 1 thợ | 0 thợ và không có kênh khác |
| 2 | Trung vị `t_gone − t_move` trên lượt rời ban ngày (H4) | ≥ 10 s | 5–10 s: chỉ giữ cảnh báo sớm khi đặt được vạch ra xa | < 5 s: bỏ cảnh báo sớm, giữ răn đe và clip |
| 2 | Lượt người khác dịch xe hợp lệ (H5) | ≤ 10 lượt/ngày/quán | 10–30: chỉ báo sớm khi không có chế độ xếp xe và không có ai vừa ra cửa | > 30: cảnh báo sớm chỉ dùng ngoài giờ |
| 2 | Pipeline hiện có bắt lượt rời ban ngày trên video thật | ≥ 80% trước fine-tune hoặc ≥ 90% sau | 70–90% sau fine-tune: thêm một tháng dữ liệu | < 70% sau fine-tune |
| 2 | Nhân viên phản ứng kịp trong thử nghiệm Wizard of Oz | ≥ 50% số lần | 25–50%: ưu tiên loa tự phát thay vì chờ người | < 25% và loa không được chấp nhận |
| 2 | Quán thử loa muốn giữ sau 1 tuần (H6) | ≥ 2/3 | 1/3–2/3: chỉ cho bấm tay | < 1/3: bỏ loa ban ngày |
| 2 | Tìm clip bằng công cụ hiện có (H7) | > 10 phút hoặc thất bại ≥ 50% lần: clip là giá trị bán được | | < 3 phút và thành công: clip không phải điểm khác biệt |

Kết luận ở cổng 2 là một trong ba: **Tiếp tục** (mở lại code theo thứ tự giá trị đã chứng minh), **Đổi phân khúc hoặc định vị** (ghi rõ phân khúc và giá trị mới), hoặc **Dừng**.

## 10. Pháp lý (TUY-104, TUY-105)

Đặt một buổi tư vấn với luật sư trong tuần 1–2, mang theo các câu hỏi:

1. Quảng cáo "AI hỗ trợ trông xe" có làm quán bị coi là bên nhận giữ xe và phải bồi thường không? Nên viết biển và điều khoản thế nào?
2. Phát câu loa ở khu để xe có rủi ro gì (xúc phạm danh dự nếu nhầm)? Câu nào an toàn?
3. Giao clip cho công an và cho khách khi tranh chấp: cần làm mờ người khác không, cần biên bản gì?
4. Mẫu thỏa thuận quay video pilot và biển thông báo có đủ theo Nghị định 13/2023 và Luật Bảo vệ dữ liệu cá nhân 2025 không?
5. Trọng số OSNet huấn luyện trên MSMT17 (chỉ cho nghiên cứu) có dùng được trong bản bán không, hay phải huấn luyện lại (TUY-105)?

## 11. Lịch 6 tuần

| Tuần | Ngày | Việc chính | Linear |
|---|---|---|---|
| 1 | 23/11 – 29/11 | Hoàn thiện phiếu phần cứng và kịch bản phỏng vấn; in bốn thẻ giá trị; viết mẫu thỏa thuận quay và biên nhận cọc; lập danh sách 30–35 quán và 4–5 thợ camera; thử phiếu ở 2 quán và chỉnh; hẹn luật sư | TUY-99, TUY-104 |
| 2 | 30/11 – 06/12 | 10–12 phỏng vấn chủ quán kèm phiếu phần cứng; phỏng vấn thợ camera; buổi luật sư | TUY-100, TUY-101, TUY-156 |
| 3 | 07/12 – 13/12 | 10–12 phỏng vấn tiếp; đưa đề nghị đặt cọc; chọn 3–5 quán pilot; bắt đầu quay video; thử luồng tự cài bằng bản giấy với 5 chủ quán | TUY-101, TUY-102, TUY-143 |
| 4 | 14/12 – 20/12 | Quay tiếp; Wizard of Oz và thử loa ở 2–3 quán; thử tìm clip; dàn dựng kịch bản; **cổng 1 ngày 20/12** | TUY-102, TUY-103 |
| 5 | 21/12 – 27/12 | Gán nhãn; đo `t_move`, `t_gone`, lượt dịch xe hợp lệ; chạy pipeline offline trên video thật; hỏi lại quán thử loa | TUY-102, TUY-157 |
| 6 | 28/12/2026 – 03/01/2027 | Tổng hợp insight, ma trận tương thích, khoảng giá; viết bản quyết định; **cổng 2 ngày 03/01/2027** | TUY-100, TUY-101 |

Nếu đến cuối tuần 3 có dưới 3 quán đạt bậc cam kết 2, rút ngắn: bỏ tuần 5, chuyển thẳng sang tổng hợp và họp cổng sớm. Tuần 6 có Tết Dương lịch, nên dồn phỏng vấn bổ sung vào trước 31/12.

## 12. Bàn giao cuối P0

1. Bảng tổng hợp phỏng vấn (mỗi người một dòng) và một trang insight chính, có trích dẫn nguyên văn.
2. Ma trận tương thích phần cứng của tất cả quán đã khảo sát.
3. Khoảng giá đề xuất và cách thu (phí lắp, gói năm), có số quán đặt cọc theo từng mức.
4. Bộ dữ liệu video có nhãn và kết quả chạy pipeline offline.
5. Kết quả ba thử nghiệm ở mục 8.
6. Bản quyết định ở cổng 2, kèm thứ tự ưu tiên các tính năng ở [kế hoạch mục 6](ai-parking-guard-plan.md#6-tính-năng-bổ-sung-sau-đánh-giá-khả-thi-chờ-kiểm-chứng).

## 13. Chi phí ước lượng

Đây là ước lượng sơ bộ, chưa có báo giá:

| Khoản | Ước lượng |
|---|---|
| Quà cảm ơn 30–35 người | 3–6 triệu |
| Người dàn dựng kịch bản (2–3 người, 2 buổi) | 1–2 triệu |
| Ổ cứng mã hóa lưu video, loa bluetooth thử nghiệm | 1,5–2,5 triệu |
| Tư vấn luật sư (một buổi) | 2–5 triệu |
| Đi lại | 1–2 triệu |
| **Tổng** | **khoảng 8,5–17,5 triệu** |

Tiền cọc nhận được không tính vào ngân sách, giữ riêng để hoàn lại.

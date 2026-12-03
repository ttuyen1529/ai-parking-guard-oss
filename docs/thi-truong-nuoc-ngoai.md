# AI Parking Guard có hợp thị trường nước ngoài không?

Nghiên cứu bàn giấy, ngày 23/11/2026. Không có code. Mục tiêu: xếp hạng thị trường ngoài Việt Nam mà mô hình "dùng camera/NVR có sẵn của cửa hàng nhỏ để cảnh báo trộm xe máy của khách" có thể dùng lại, và liệt kê những gì phải kiểm chứng trước khi đầu tư.

**Quy ước:** **[Nguồn]** là số liệu hoặc sự kiện có link bên dưới. **[Suy luận]** là nhận định của tôi từ các nguồn đó, chưa được ai xác nhận. Nhiều con số khác năm, khác định nghĩa (báo cáo cảnh sát và khảo sát nạn nhân), nên không so trực tiếp giữa các nước.

## Kết luận ngắn

1. **Chưa nên ra nước ngoài trước khi P0 ở Việt Nam đạt.** Rủi ro lớn nhất của sản phẩm là chủ quán có trả tiền không, và rủi ro đó y hệt ở mọi nước dưới đây. **[Suy luận]**
2. Nếu P0 đạt, **Indonesia là ứng viên số 1**: thị trường xe máy lớn nhất khu vực, cấu trúc cửa hàng nhỏ và chỗ đỗ trước cửa giống Việt Nam, và có "nỗi đau" rõ là juru parkir (người giữ xe tự phát) mà chủ minimarket không muốn. **[Nguồn + Suy luận]**
3. **Philippines và Thái Lan** là nhóm thứ hai. **Ấn Độ** lớn nhất về số vụ trộm xe hai bánh nhưng giá chấp nhận được rất thấp và rất phân mảnh, nên để sau. **[Suy luận]**
4. Các thị trường "kề cận" ở châu Âu/Nhật (trộm xe đạp, e-bike) có nỗi đau lớn và khả năng chi trả cao hơn, nhưng là một sản phẩm khác (bãi xe đạp, nhà ga, chung cư), chịu GDPR và EU AI Act. Không phải đường mở rộng ngắn. **[Suy luận]**
5. Đối thủ thật sự không phải startup mà là **AI có sẵn trong NVR Hikvision/Dahua** (phát hiện xâm nhập, lảng vảng) mà cửa hàng có thể đã mua. Lợi thế duy nhất đáng bảo vệ là logic "người lấy xe có phải người đã gửi xe không", thứ mà analytics chung không làm. **[Nguồn + Suy luận]**

## Bảng xếp hạng

| Hạng | Thị trường | Quy mô xe máy | Tín hiệu trộm xe | Tập quán giữ xe ở cửa hàng nhỏ | Dữ liệu cá nhân | Đánh giá |
|---|---|---|---|---|---|---|
| (gốc) | Việt Nam | ~73–75 triệu xe đăng ký (Bộ GTVT, số cuối 2023) **[Nguồn]** | Chưa tra trong đợt này | Giữ xe miễn phí hoặc thu phí tại quán; là giả thuyết P0 | Nghị định 13/2023, Luật BVDLCN (chưa tra trong đợt này) | Thị trường kiểm chứng đầu tiên |
| 1 | **Indonesia** | ~132 triệu xe máy (2023); tổng 164 triệu xe, ~83% là xe máy (Korlantas, 8/2024) **[Nguồn]** | Trộm là tội phổ biến nhất 2024 (29,92% làng/phường có ghi nhận) **[Nguồn]**; 3.136 vụ trộm xe máy chỉ trong 1–4/2023 theo số cảnh sát **[Nguồn]** | Parkir minimarket theo quy định là miễn phí ở Jakarta, nhưng gần như mọi minimarket bị juru parkir liar chiếm, có nơi do ormas quản lý **[Nguồn]** | UU PDP 27/2022, hết chuyển tiếp 10/2024; phạt hành chính tới 2% doanh thu; PP 33/2026 có hiệu lực 16/01/2027 **[Nguồn]** | Phù hợp nhất về cấu trúc |
| 2 | **Philippines** | 6,83 triệu xe máy/xe ba bánh đăng ký trong 1–9/2023; 62% phương tiện năm 2018 là xe máy **[Nguồn]** | HPG: 964 vụ trộm xe máy nửa đầu 2025; Bộ trưởng DILG nói ~30.000 vụ/năm (2024) **[Nguồn]**. Hai số lệch nhau nhiều | Chưa tra được tập quán giữ xe ở sari-sari store | Data Privacy Act 2012 (chưa tra chi tiết đợt này) | Tiếng Anh, dễ thử từ xa |
| 3 | **Thái Lan** | ~22,6 triệu xe máy cá nhân (1/2024) **[Nguồn]** | Số toàn quốc mới nhất tìm được: 10.674 xe máy bị trộm (10/2013–9/2014) **[Nguồn]** | Chưa tra | PDPA; PDPC lấy ý kiến dự thảo hướng dẫn CCTV (4/2026), có dự luật sửa PDPA **[Nguồn]** | Thu nhập cao hơn, nỗi đau chưa rõ |
| 4 | **Ấn Độ** | 17,1 triệu xe hai bánh đăng ký mới chỉ trong 2023 **[Nguồn]** | NCRB 2021: 209.960 xe máy/scooter bị trộm, chỉ 56.509 tìm lại **[Nguồn]** | Chưa tra | DPDP Act; nghĩa vụ chính có hiệu lực ~13/05/2027 **[Nguồn]** | Nỗi đau lớn, giá rất thấp, phân mảnh |
| Kề cận | Hà Lan (xe đạp) | — | 928.000 xe đạp bị trộm năm 2023 (khảo sát CBS), thiệt hại 698 triệu euro, chỉ 40% đi báo **[Nguồn]** | Không có "cửa hàng nhỏ giữ xe" | GDPR + EDPB Guidelines 3/2019 + EU AI Act | Sản phẩm khác |
| Kề cận | Nhật (xe đạp) | — | ~31,6% vụ trộm cắp năm 2022 là trộm xe đạp; ~170.000 vụ năm 2025 **[Nguồn]** | Bãi xe đạp nhà ga, siêu thị | APPI (chưa tra) | Sản phẩm khác |

## Từng thị trường

### 1. Indonesia

- **Quy mô.** ~132 triệu xe máy năm 2023 **[Nguồn]**, gần gấp đôi Việt Nam. Tây Java có số vụ trộm phương tiện cao nhất nước **[Nguồn]**.
- **Ai giữ xe.** Ở Jakarta, Dishub nói đỗ xe ở minimarket phải miễn phí, juru parkir không được ép trả tiền **[Nguồn]**. Thực tế detikOto (1/2026) mô tả gần như mọi minimarket ở Jakarta bị jukir liar "chiếm", nhiều người chỉ xin phép miệng, một số do ormas quản lý và chủ cửa hàng phải thương lượng **[Nguồn]**. Khách than phiền trả Rp2.000 chỉ để mua nhanh **[Nguồn]**. Có ý kiến cho rằng trộm xe xảy ra chính vì không có người giữ xe **[Nguồn, bài người dùng kumparan, không phải tòa soạn]**.
- **Trách nhiệm pháp lý.** Tòa án tối cao (MA) nhiều lần coi bãi giữ xe có thu phí là hợp đồng gửi giữ, và điều khoản "mất xe không chịu trách nhiệm" trên vé bị vô hiệu theo Điều 18 Luật Bảo vệ người tiêu dùng (ví dụ 3416 K/Pdt/1985, 1264 K/Pdt/2003, 01 K/Per.Kons/2006, 2078 K/Pdt/2009, vụ Anny R Gultom kiện Secure Parking) **[Nguồn; số hiệu cần đối chiếu trên Direktori Putusan MA]**. Chưa tìm thấy án nào buộc minimarket chịu trách nhiệm ở chỗ đỗ miễn phí **[Nguồn: không tìm thấy]**.
- **Đề xuất giá trị.** "Camera thay jukir" cho minimarket độc lập và warung: chủ quán bỏ được khoản phí jukir mà khách ghét, vẫn có người "trông" xe. Bãi thu phí có động lực mạnh hơn vì đã chịu trách nhiệm pháp lý khi mất xe. **[Suy luận]**
- **Rủi ro.** Đuổi jukir có thể gây xung đột với ormas, chủ quán có thể sợ hơn là mừng **[Suy luận từ Nguồn]**. Chuỗi lớn (Alfamart, Indomaret) mua tập trung, không phải khách "cửa hàng nhỏ" **[Suy luận]**. Phải bản địa hóa tiếng Indonesia và kênh cảnh báo (WhatsApp phổ biến hơn Zalo) **[Suy luận]**.
- **Đối thủ.** Nodeflux (Jakarta, thành lập 2016, VisionAIre) làm video analytics cho thành phố thông minh, nhận diện biển số và khuôn mặt, không thấy sản phẩm cho cửa hàng nhỏ **[Nguồn]**.

### 2. Philippines

- Xe máy là loại phương tiện đăng ký nhiều nhất **[Nguồn]**, doanh số 2024 vượt 1,6 triệu xe **[Nguồn]**.
- Số trộm xe máy không thống nhất: HPG báo 964 vụ nửa đầu 2025, DILG nói ~30.000 vụ/năm **[Nguồn]**. Có thể khác cách đếm. Từ 9/2024 PNP và LTO chia sẻ dữ liệu để tra xe bị trộm ngay **[Nguồn]**.
- Union Community (Hàn Quốc) bán hệ thống UBio-X MPass kết hợp nhận diện khuôn mặt và biển số chống trộm xe máy ở bãi đỗ tại Philippines **[Nguồn]**. Đây là đối thủ gần ý tưởng nhất tìm được, nhưng cần phần cứng riêng.
- Lợi thế: tiếng Anh, dễ phỏng vấn từ xa. Thiếu: chưa biết tập quán giữ xe ở sari-sari store và ai chịu trách nhiệm. **[Suy luận]**

### 3. Thái Lan

- ~22,6 triệu xe máy cá nhân **[Nguồn]**. Số trộm xe máy toàn quốc mới nhất tìm được đã cũ (2014) **[Nguồn]**; Bangkok 2025 có 4.930 vụ tài sản, gồm trộm xe, giảm so với năm trước **[Nguồn]**.
- PDPC đang soạn hướng dẫn CCTV (dự thảo lấy ý kiến 4/2026, tập trung khu dân cư/chung cư) **[Nguồn]**. Bảng thông báo có camera là thông lệ ở cơ quan nhà nước **[Nguồn]**.
- Không thấy dữ liệu cho thấy trộm xe ở cửa hàng là nỗi đau lớn. **[Suy luận: cần kiểm chứng trước khi xếp cao hơn]**

### 4. Ấn Độ

- Xe hai bánh là loại bị trộm nhiều nhất (209.960 vụ năm 2021) **[Nguồn]**. Acko cho rằng trộm xe năm 2023 tăng 2,5 lần so với 2022 **[Nguồn, báo cáo tư nhân]**. Delhi-NCR chiếm phần lớn.
- DPDP Rules 2025 có hiệu lực theo giai đoạn, nghĩa vụ chính từ ~13/05/2027 **[Nguồn]**. Chưa rõ cửa hàng ghi CCTV có là "Data Fiduciary" chịu nghĩa vụ đầy đủ không **[Suy luận]**.
- Quy mô lớn nhưng giá chấp nhận được của kirana store rất thấp, kênh bán phân mảnh. **[Suy luận]**

### Thị trường kề cận (châu Âu, Nhật, Mỹ)

- Hà Lan mất ~928.000 xe đạp/năm **[Nguồn]**. Nỗi đau thật nhưng nằm ở bãi xe đạp nhà ga, trường, chung cư, không phải "quán nhỏ giữ xe cho khách". **[Suy luận]**
- EDPB yêu cầu nêu rõ mục đích trước khi ghi hình và có bảng thông báo nhiều lớp **[Nguồn]**. Phân tích hành vi bằng AI ở nơi công cộng có thể bị xem xét thêm theo EU AI Act (chưa tra trong đợt này). **[Suy luận]**
- **Veesion** (Pháp) là bằng chứng mạnh nhất cho mô hình "AI chạy trên camera có sẵn của cửa hàng": gọi vốn 38 triệu euro Series B (5/2025), cài ở 5.000–6.000+ cửa hàng **[Nguồn]**. Giá: "vài trăm USD/tháng" theo NBC Boston, và gói 5 camera 99 USD/tháng trên AWS Marketplace **[Nguồn]**. Nó phát hiện hành vi giấu hàng, không phải trộm xe.

## Đối thủ và giá thay thế

| Đối thủ | Làm gì | Giá tham khảo | Khác gì AI Parking Guard |
|---|---|---|---|
| Hikvision AcuSense NVR | Phân loại người/xe, vượt hàng rào ảo, xâm nhập vùng | NVR 8 kênh ~320–380 USD, 16 kênh ~650 USD (blog, giá không thống nhất) **[Nguồn]** | Báo động khi có người vào vùng, không biết ai là chủ xe **[Suy luận]** |
| Dahua WizSense NVR | Xâm nhập vùng, lảng vảng, ANPR | NVR 8 kênh ~483 AUD gồm GST **[Nguồn]** | Như trên |
| Veesion | Phát hiện trộm hàng trong cửa hàng | Từ 99 USD/tháng cho 5 camera (AWS) **[Nguồn]** | Khác use case; chứng minh mô hình thuê bao trên camera sẵn có |
| Union Community UBio-X MPass | Khuôn mặt + biển số ở bãi xe máy | Không có giá | Cần phần cứng riêng, nhắm bãi xe lớn **[Nguồn + Suy luận]** |
| Nodeflux | Video analytics thành phố thông minh | Không có giá | Khách hàng chính phủ, không nhắm cửa hàng nhỏ **[Nguồn]** |
| Juru parkir / bảo vệ | Người trông xe | Rp2.000 mỗi lượt do khách trả **[Nguồn]** | Đây là thứ cần thay thế ở Indonesia |

Không tìm thấy startup Đông Nam Á nào chuyên cảnh báo trộm xe máy ở cửa hàng bằng camera có sẵn **[Nguồn: không tìm thấy]**. Điều này có thể là khoảng trống, hoặc là dấu hiệu không ai trả tiền cho nó **[Suy luận]**.

## Những gì cần kiểm chứng (theo thứ tự)

1. **P0 Việt Nam trước.** Mọi câu hỏi về khả năng chi trả ở nước ngoài đều phụ thuộc vào kết quả này.
2. **Indonesia, phỏng vấn từ xa 10–15 chủ minimarket độc lập/warung** (qua người quen hoặc nhóm Facebook/WhatsApp chủ cửa hàng):
   - Có từng mất xe của khách không, ai đền, có bị kiện không?
   - Đang trả gì cho jukir (tiền, lợi ích cho ormas)? Muốn bỏ jukir không, có sợ hậu quả không?
   - Có NVR/camera không, hãng nào, có bật AI xâm nhập chưa?
   - Có trả 50.000–100.000 Rp/tháng cho cảnh báo không? **[Suy luận: khoảng giá cần thử, chưa có nguồn]**
3. **Indonesia, tra án và luật** về trách nhiệm của cửa hàng cho chỗ đỗ miễn phí, và yêu cầu UU PDP/PP 33/2026 với CCTV có phân tích AI. Hỏi luật sư địa phương.
4. **So sánh trực tiếp với AI có sẵn trong NVR**: cài thử AcuSense/WizSense trên cảnh quay quán thật, đo xem báo động xâm nhập có đủ dùng không. Nếu đủ, lợi thế của sản phẩm rất mỏng.
5. **Philippines**: tra tập quán giữ xe ở cửa hàng nhỏ và chọn một thành phố (Quezon City có nhiều vụ trộm xe máy nhất theo Inquirer) **[Nguồn]**.
6. Để sau: Thái Lan (cần bằng chứng nỗi đau), Ấn Độ (cần bằng chứng giá), châu Âu/Nhật (sản phẩm khác).

## Nguồn

**Indonesia**
- [BPS, Crime Statistics 2024/2025](https://www.bps.go.id/en/publication/2025/12/12/2edc8ea4c35b19ba912fc7e4/crime-statistics-2024-2025.html)
- [Databoks, trộm là tội phổ biến nhất đến 4/2023](https://databoks.katadata.co.id/en/demographics/statistics/2ee8ddaddfcb062/theft-the-most-frequent-crime-in-indonesia-until-april-2023)
- [Databoks, Tây Java nhiều vụ trộm phương tiện nhất](https://databoks.katadata.co.id/en/demographics/statistics/199669049c0c01e/west-java-has-the-highest-number-of-motor-vehicle-theft-cases-in-indonesia)
- [Databoks, 132 triệu xe máy năm 2023](https://databoks.katadata.co.id/en/transportation-logistics/statistics/6699ee94b5052/there-were-132-million-motorcycles-in-indonesia-in-2023)
- [CNN Indonesia, 164 triệu xe, 83% là xe máy](https://www.cnnindonesia.com/otomotif/20241004133318-579-1151516/ju)
- [CNA, 168 triệu xe (4/2025)](https://www.cna.id/indonesia/kendaraan-bermotor-indonesia-tembus-168-jutaan-paling-banyak-di-mana-31031)
- [detikOto, parkir minimarket gratis](https://oto.detik.com/motor/d-7328227/parkir-motor-di-minimarket-gratis-kalau-ada-jukir-cuekin-aja)
- [detikOto, jukir liar](https://oto.detik.com/berita/d-8300938/diminta-bayar-parkir-liar-jangan-kasih-senyumin-aja)
- [Gridoto, jukir ở minimarket hợp pháp hay không](https://www.gridoto.com/read/222496528/tukang-parkir-di-minimarket-legal-atau-ilegal)
- [Gridoto, Alfamart phản hồi về jukir liar](https://www.gridoto.com/amp/222498936/juru-parkir-liar-menjamur-di-gerai-minimarket-begini-tanggapan-manajemen-alfamart)
- [Otomotifnet, người dân than trả Rp2.000](https://otomotifnet.gridoto.com/read/233049392/curhat-warga-terkait-jukir-di-miminarket-bayar-rp-2-ribu-padahal-cuma-belanja-sebentar)
- [Okezone, Pemda phải dẹp parkir liar ở minimarket](https://economy.okezone.com/read/2024/05/17/320/3009915/pemda-wajib-tertibkan-parkir-liar-di-minimarket)
- [Kumparan (bài người dùng), cần người giữ xe ở minimarket](https://kumparan.com/user-26102021012321/banyak-kasus-curanmor-sosok-tukang-parkir-sangat-dibutuhkan-di-minimarket-1yJXXwrW4mH)
- [Hukumonline, trách nhiệm của bãi giữ xe khi mất xe](https://www.hukumonline.com/klinik/a/tanggung-jawab-pengelola-parkir-saat-kendaraan-hilang-lt4febf6d28c5e3)
- [Hukumonline, MA xử thắng cho chủ xe bị mất](https://www.hukumonline.com/detail.asp?cl=Berita&id=14517)
- [MA Marinews, phân tích vụ Anny R Gultom kiện Securindo Packatama](https://marinews.mahkamahagung.go.id/putusan/telaah-putusan-ganti-rugi-mobil-kijang-0cH)
- [FPF, tổng quan UU PDP](https://fpf.org/blog/indonesias-personal-data-protection-bill-overview-key-takeaways-and-context/)
- [Norton Rose Fulbright, điểm chính UU PDP](https://nortonrosefulbright.com/en/knowledge/publications/31bce8f0/highlights-of-indonesias-personal-data-protection-law)
- [RSM Indonesia, PP 33/2026](https://www.rsm.global/indonesia/sites/default/files/media/publications/Client%20Alert/2026/RSM%20Indonesia%20Client%20Alert%20-%20PP%20332026%20Six%20Implementation%20Priorities%20before%2016%20January%202027.pdf)
- [KrASIA, Nodeflux](https://kr-asia.com/indonesian-startup-nodeflux-develops-world-class-vision-ai-tech-startup-stories)
- [CB Insights, Nodeflux](https://www.cbinsights.com/company/nodeflux)

**Philippines**
- [Manila Bulletin, HPG: trộm xe giảm nửa đầu 2025](https://mb.com.ph/2025/07/03/hpg-carnapping-cases-down-by-85-in-1st-half-of-2025)
- [Manila Bulletin, PNP-LTO hợp tác chống trộm xe máy](https://mb.com.ph/2024/9/27/joint-pnp-lto-team-in-fight-vs-motorcycle-theft)
- [Philstar, PNP-LTO](https://philstar.com/police-metro/2024/09/29/2388775/pnp-ltosanib-puwersa-vs-motorcycle-theft)
- [Inquirer, Quezon City nhiều vụ trộm xe máy nhất](https://newsinfo.inquirer.net/717499/qc-highest-in-motorcycle-thefts/amp)
- [Statista, đăng ký xe máy Philippines](https://statista.com/statistics/1455500/philippines-total-motorcycle-registration)
- [ABS-CBN, mỗi tháng thêm 160.000 xe máy](https://abs-cbn.com/business/2024/9/30/rider-nation-philippines-adds-160-000-new-motorcycles-a-month-811)
- [Manila Bulletin, doanh số xe máy 2024](https://mb.com.ph/2025/2/16/motorcycle-sales-up-8-in-2024-over-1-6-million-units-sold)
- [MotoDeal, hệ thống nhận diện khuôn mặt cho xe máy](https://www.motodeal.com.ph/articles/motorcycle-news-philippines/tech-company-developing-facial-recognition-security-feature-motorcycles)

**Thái Lan**
- [Statista, số xe máy đăng ký ở Thái Lan](https://www.statista.com/statistics/1179962/thailand-number-of-registered-motorcycles/)
- [Bangkok Post, 44 triệu xe đăng ký](https://bangkokpost.com/thailand/general/2707904/thailand-has-44m-registered-vehicles)
- [Wikipedia, Crime in Thailand (số liệu RTP 2013–2014)](https://Www.Wikipedia.org/wiki/Crime_in_Thailand)
- [Thaiger, tội phạm Bangkok giảm 17% năm 2025](https://thethaiger.com/news/national/bangkok-crime-rates-drop-17-in-2025-arrests-improve)
- [Tilleke & Gibbins, dự thảo hướng dẫn PDPA](https://www.tilleke.com/insights/thailands-public-consultation-on-proposed-pdpa-guidelines-key-updates)
- [TCEB, thông báo sử dụng CCTV](https://www.tceb.or.th/uploads/policy/pdf/4.Privacy%20PolicyNotice%20for%20the%20Use%20of%20Closed%20Circuit%20Television%20Cameras-TCEB-02082022.pdf)

**Ấn Độ**
- [Autocar Pro, xe hai bánh bị trộm nhiều nhất năm 2021](https://www.autocarpro.in/news-national/twowheelers-top-list-of-stolen-vehicles-in-2021-102899)
- [Business Today, trộm xe tăng 2,5 lần (Acko)](https://www.businesstoday.in/amp/personal-finance/news/story/vehicle-theft-increases-by-25x-in-india-in-2024-wagonr-topping-the-charts-report-421306-2024-03-13)
- [Siasat, 17,1 triệu xe hai bánh đăng ký năm 2023](https://www.siasat.com/india-sold-more-two-wheelers-than-china-in-2023-as-rural-consumption-surges-3142223)
- [Grant Thornton, lộ trình DPDP](https://www.grantthornton.in/en/insights/articles/dpdp-act-businesses-should-prepare-now-for-phased-obligations/)
- [Hogan Lovells, DPDP có hiệu lực](https://www.hoganlovells.com/en/publications/indias-digital-personal-data-protection-act-2023-brought-into-force-)

**Việt Nam (đối chiếu)**
- [VietnamNet, thị trường xe máy 2024](https://vietnamnet.vn/en/domestic-motorcycle-market-remains-challenging-in-2024-2290400.html)
- [Dân trí (DTiNews), ~75 triệu xe máy lưu hành](https://dtinews.dantri.com.vn/print/20241026112714021.htm)

**Châu Âu, Nhật**
- [CBS, thiệt hại tài chính do tội phạm năm 2023](https://www.cbs.nl/en-gb/news/2024/49/citizens-suffered-more-financial-loss-from-crime-in-2023)
- [IamExpat, trộm xe đạp ở Hà Lan tăng 30%](https://www.iamexpat.nl/expat-info/dutch-news/bicycle-thefts-netherlands-increased-30-percent-last-year)
- [EDPB Guidelines 3/2019 về thiết bị video](https://edpb.europa.eu/our-work-tools/our-documents/guidelines/guidelines-32019-processing-personal-data-through-video_en)
- [Hunton, tóm tắt hướng dẫn EDPB](https://www.hunton.com/privacy-and-cybersecurity-law-blog/edpb-adopts-guidelines-on-data-processing-through-video-devices)
- [Statista, tỷ lệ các loại trộm cắp ở Nhật 2022](https://statista.com/statistics/1266043/japan-share-recognized-theft-offenses-by-type)
- [Japan Today, tội phạm năm 2025](https://static.japantoday.com/category/crime/774-142-criminal-offenses-reported-in-2025-up-for-4th-consecutive-year)

**Đối thủ**
- [The Next Web, Veesion gọi vốn](https://thenextweb.com/news/us-shoplifting-epidemic-veesion-french-ai-cameras-startup-funding)
- [NBC Boston, AI chống trộm hàng ở cửa hàng nhỏ](https://www.nbcboston.com/investigations/consumer/ai-is-helping-small-businesses-stop-shoplifting-in-their-stores/3314063/?amp=1)
- [AWS Marketplace, gói Veesion](https://aws.amazon.com/marketplace/pp/prodview-hzdslwcd4sxzi)
- [Hikvision, AcuSense cho hộ gia đình và SMB](https://www.hikvision.com/africa/newsroom/blog/ai-security-for-homeowners-and-smbs-has-arrived--with-acusense-f)
- [Security Wholesalers, so sánh WizSense và AcuSense](https://www.securitywholesalers.com.au/guides/dahua/dahua-wizsense-vs-hikvision-acusense/)
- [PVR Blog, NVR có AI tốt nhất](https://pvrblog.com/nvr/best-ai-nvr/)
- [SpyMonkey, Dahua NVR4208-8P-AI](https://www.spymonkey.com.au/products/dahua-8-channel-network-video-recorder-16mp-wizsense-pro-series-quick-pick-dhi-nvr4208-8p-ai-anz)

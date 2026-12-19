# Annotator V1.6.0: Model önerileri

Program YOLO ve SAM ile maske önerir. **Siz kabul etmeden hiçbir öneri etiket olmaz.** Ok tuşları, Ctrl+S, Save Draft, kapatma,
Export working ve Reconcile önerileri etikete çevirmez.

## Hazırlık

1. Dataset → MobileSAM backend ile Detector klasörünü seçin (bir kez yeterli).
2. Modeller Detector içindeki `models\` klasöründen gelir. Her `.pt` dosyasının yanında aynı adlı `.json` olmalı.
   Gerekli alanlar: `dosya`, `sha256`, `sinif_sirasi`, `imgsz`. Eksik alan veya yanlış SHA256 varsa model yüklenmez.
3. `"demo_modeli": true` olan tek model açılışta seçili gelir. Yoksa veya birden fazlaysa siz seçersiniz.

## Öneri üretme

Sağdaki **Model önerileri** bölümünü kullanın.

| Ayar | Anlamı |
|---|---|
| A: Mevcut kutular + SAM | Poligonu olmayan kutulara SAM maskesi |
| B: YOLO + SAM | YOLO nesneyi bulur, SAM aynı kutuya maske çıkarır |
| Çukur / Kasis | Sınıf başına eşik. Başlangıç 0,15 ve 0,25. Kural: puan > eşik |
| Demo eşiklerini kullan | Model JSON'undaki değerleri getirir, dosyayı değiştirmez |

- **Bu görüntü:** yalnız açık görüntü. **Tüm veri seti:** hemen başlar ve arka planda çalışır; bu sırada etiketlemeye devam edebilirsiniz.
- İlk görüntü modeller yüklendiği için yavaştır.
- **İptal** edilen veya yarım kalan iş tekrar başlatılınca, aynı model, aynı iki eşik ve aynı görüntü için biten işler atlanır.
- Aynı sınıftan mevcut bir nesne veya kutuyla yarıdan fazla örtüşen YOLO sonucu önerilmez (IoU ≥ 0,5).
- Eşiği yükseltmek, düşük puanlı önerileri gizler. Eşiği düşürdükten sonra yeni sonuç için yeniden çalıştırın.

## Karar verme

Öneriler pembe ve kesik çizgilidir. Üzerinde kaynak ve puan yazar. Soldaki listede `[3]`, üç bekleyen öneri demektir.

| Tuş | İş |
|---|---|
| A | Seçili öneriyi kabul et |
| X | Seçili öneriyi reddet. Kaynak kutu kalır |
| M | SAM ve YOLO poligonu arasında geçiş |
| Shift+A | Yalnız bu görüntüdeki bütün önerileri kabul et |
| Shift+X | Reddet ve boş kaynak kutuyu da kaldır |
| Ctrl+Z / Ctrl+Y | Kararı geri al / yinele |

- Kutu önerisi kabul edilince yeni nesne eklenmez, o kutunun poligonu dolar.
- Düzeltme kabulden sonra köşelerle yapılır. Model bilgisi silinmez, `human_edited` işaretlenir.
- Yazı kutusundayken kısayollar çalışmaz.
- Filtrede **Önerisi bekleyenler** yalnız karar bekleyen görüntüleri gösterir.
- Bütün önerileri reddetmek görüntüyü negatif yapmaz. Negatif yalnız **Confirm no target objects** ile olur.
- Model değiştirince yalnız seçili modelin YOLO önerileri görünür. Kutu + SAM önerileri YOLO modeline bağlı değildir, hep görünür.
- "SAM: draw box" ve "SAM: selected object" sonuçları da artık öneridir. Seçili nesnenin poligonu varsa, kabul onu değiştirir.

## Korunan görüntüler (isteğe bağlı)

Kendi test görüntülerinizde model çalışmasını istemiyorsanız, çalışma alanına `configs\protected_images.json` ekleyin.
Listedeki görüntülerde YOLO ve SAM çalışmaz. Biçim, SHA256 listesidir:

```json
["64 karakterlik SHA256", "..."]
```

Liste yoksa program normal çalışır. Liste bozuksa bunu bildirir ve düzeltilene kadar hiçbir görüntüde model çalıştırmaz.

## Dosyalar

- Öneriler: `annotations\model-proposals\`. Kabul ve ret burada değil, görüntünün kendi kaydında tutulur.
- Her öneride görüntü, YOLO ve SAM SHA256 değerleri, puanlar, eşik, iki poligon ve çevirici sürümü vardır.
- Detector tarafında: `scripts\annotator_model_worker.py`, `sam_geometry_v3.py`, `sam_raster_job_v3.py`.
- Geçici görüntü kopyası: Detector `.runtime\annotator-jobs\`. Oturum başına tek dosya, her görüntüde üzerine yazılır.

## Sorun olursa

- Bir görüntü başarısız olursa iş sürer, görüntü sonraki çalıştırmada yeniden denenir. Art arda beş hatada iş durur.
- Model işçisi çökerse kendiliğinden yeniden başlar. Annotator kapanınca işçi de kapanır.
- Eski sürümle açarsanız kabul edilmiş etiketler görünür, bekleyen öneriler görünmez.

Çalışma alanı, oturumlar ve taşıma için paketteki `RELEASE_GUIDE.md` dosyasına bakın (kaynakta `docs/ANNOTATOR_V1_5_4_WORKSPACE.md`).

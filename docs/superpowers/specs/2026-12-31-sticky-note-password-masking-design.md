# Yapışkan Notlarda Otomatik Şifre Gizleme — Tasarım Özeti

**Tarih:** 2026-12-31
**Boyut:** Küçük değişiklik

## Amaç ve Kapsam
Kullanıcı yapışkan notlara şifre, PIN veya anahtar yazdığında kart ekranda açık dururken hassas değerlerin görünmemesini sağlamak; yalnızca istendiğinde tek tıkla görüntülenip kopyalanabilmesini sunmak.

### Kapsam Dışı (Non-goals)
- Yapışkan notların diskte (`SessionStorageService`) şifrelenmesi veya ana parola/PIN kilidi eklenmesi (bunun için mevcut DPAPI tabanlı Şifre Kasası kullanılmaya devam eder).
- Düzenleme penceresinde (`EditNoteModalOverlay`) maskeleme (kullanıcı metni düzenlerken ham içeriği görür).

## Değerlendirilen Yaklaşımlar
1. **Satır bazlı gizli kapsül (Seçilen):** `BuildNoteDocument` içinde algılanan şifre değerleri satır içi etkileşimli bir kapsül (`InlineUIContainer`) olarak `••••••••` şeklinde maskelenir; yanında **👁️** (göster/gizle) ve **📋** (açmadan kopyala) butonları bulunur.
   - *Artısı:* Tek bir şifreyi açarken nottaki diğer şifreler gizli kalır, açmadan tek tıkla kopyalama yapılabilir.
   - *Eksisi:* Her gizli alan için küçük satır içi UI bileşeni oluşturulur.
2. **Kart geneli tek kilit butonu:** Kart üst çubuğunda tek bir 👁️ butonuyla nottaki tüm şifreleri aynı anda açıp kapatma.
   - *Neden seçilmedi:* Birden fazla şifre içeren notta birini görmek için hepsini açığa çıkarır; satır bazlı hızlı kopyalama sunmaz.

## Tasarım Detayları
- **Otomatik Algılama Desenleri:** Kod blokları (` ``` `) ve satır içi backtick (`` ` ``) dışındaki normal satırlarda büyük/küçük harf duyarsız şu anahtar kelimelerden sonra gelen `:` veya `=` sonrasındaki değer otomatik gizlenir:
  - Türkçe/İngilizce anahtarlar: `şifre`, `şifrem`, `şifresi`, `sifre`, `parola`, `parolam`, `parolası`, `password`, `passwd`, `pwd`, `pass`, `pin`, `secret`, `token`, `api key`, `api_key`, `apikey`, `access key`, `private key`.
  - Ayrıca anahtar kelime olmadan istenen herhangi bir parçayı gizlemek için `||gizli_metin||` sözdizimi desteklenir (kendi kararımdır).
  - Etiket kısmı (`Password :`, `Şifre :` vb.) normal metin olarak görünür kalır; sağındaki değer maskelenir.
- **Maske ve Etkileşim:**
  - Varsayılan görünüm sabit uzunlukta `••••••••` şeklindedir (şifrenin karakter uzunluğunu da belli etmemek için).
  - **👁️** butonuna tıklandığında ilgili kapsül gerçek değeri gösterir; **15 saniye** sonra otomatik tekrar maskelenir (veya tekrar tıklanarak hemen gizlenir).
  - **📋** butonuna tıklandığında şifre ekranda açılmadan panoya kopyalanır ve buton kısa süreli `✓` geri bildirimi verir.
- **Arama ve Kopyalama Davranışı:**
  - `FilterStickyNote` aramasında maskelenen değerlerin içi aranmaz (yalnızca başlık ve gizli olmayan kısımlar aranır), böylece arama kutusuyla gizli değer tahmini engellenir.
  - Sağ tık menüsündeki "Tüm Notu Kopyala" ham metni kopyalamaya devam eder (istenirse maskeli kopyalama olarak değiştirilebilir).
- **Etkilenecek Alan:** `MainWindow.xaml.cs` içindeki not belge oluşturma (`BuildNoteDocument`), arama filtresi (`FilterStickyNote`) ve yardımcı regex/kapsül oluşturma metotları. Mevcut `StickyNoteItem` veri modeli değişmeyecek, mevcut notlar geriye dönük tam uyumlu çalışacaktır.

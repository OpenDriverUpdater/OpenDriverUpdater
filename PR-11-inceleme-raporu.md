# PR #11 İnceleme Raporu

**Başlık:** Update to SDK 11 and various UX changes  
**Yazar:** rossgalb (fork: `github.com/rossgalb/OpenDriverUpdater`)  
**Hedef depo (base):** `OpenDriverUpdater/OpenDriverUpdater`  
**İncelenen commit:** `22fd12274afb6d2ecebd4e50ef90f9574774bc69`  
**PR başlangıç tarihi:** 2026-11-15  
**Yazar beyanı:** "I am no programmer. Used Claude to do all the changes."

> **Kapsam:** Bu rapor, belirtilen commit için dosya/diff incelemesine dayanır. Kod gerçek bir Windows makinesinde çalıştırılmamış ve test sonuçları bağımsız olarak doğrulanmamıştır. Satır numaraları PR diff'iyle doğrulanmalıdır; aşağıdaki satır numaraları yaklaşık tahminlerdir.

---

## 1. İncelenen güvenlik ve davranış bulguları

### 1.1 Güven puanı olmayan sürücü önerileri filtre dışına alınıyor

**Dosya:** `src/OpenDriverUpdater.App/ViewModels/DevicesViewModel.cs`  
**Yaklaşık satır aralığı:** `CheckForUpdatesAsync` metodundaki `byDevice` oluşturma bloğu.

İncelenen koşul:

```csharp
.Where(r => r.TrustScore is null || r.TrustScore.Level > TrustLevel.Untrusted)
```

`TrustScore` değeri `null` olan kayıtlar da bu koşulla filtreyi geçiyor. Bu durum, güven puanı olmayan önerilerin de kullanıcıya sunulmasına yol açabilir. Bunun kesin hata sayılıp sayılmayacağı, projenin tanımlı güven politikasına bağlıdır.

**Sınıflandırma:** Test ve doğru güven eşiği doğrulanmadan kesin hata olarak **etiketlenmemelidir**. Bu, **potansiyel risk**dir.

**Öneri:** Güven puanı olmayan sonuçların kabul edilip edilmeyeceğini açıkça tanımlayın ve buna uygun test ekleyin. Güven eşiğini, `TrustLevel` enum değerlerinin anlamı ve projenin güven politikası doğrulanmadan varsayımla değiştirmeyin.

---

### 1.2 Geri yükleme noktası oluşturulamazsa kurulum devam ediyor

**Dosya:** `src/OpenDriverUpdater.App/ViewModels/RecommendationViewModel.cs`  
**Yaklaşık satır aralığı:** `InstallAsync` metodundaki `CreateRestorePointAsync` çağrısının hemen sonrası ve sürücü kurulum akışı.

İncelenen kod:

```csharp
var restoreOk = await safety.CreateRestorePointAsync(
    $"OpenDriverUpdater driver update {candidate.Version}", default);
if (!restoreOk)
    App.Logger.Warn("Continuing without a new restore point (Windows allows one per 24h by default)");
```

Geri yükleme noktası oluşturulamazsa yalnızca uyarı yazılıyor ve akış devam ediyor. Sürücü kurulumu başarısız olduğunda kurtarma seçeneklerini azaltabileceğinden bu, güvenlik açısından önemli bir risktir.

**Sınıflandırma:** Varsayılan davranış belirlenmeden kesin hata olarak **etiketlenmemelidir**. Bu, **potansiyel risk**dir.

**Öneri:** Varsayılan davranışın kurulumu durdurmak mı yoksa devam etmek mi olacağı açıkça belirlenmeli. Devam etme seçeneği sunulacaksa kullanıcıdan açık onay alınmalı ve karar kaydedilmelidir. Ayrıca Windows'un geri yükleme noktası sıklığı sınırlaması ile gerçek WMI/işlem hataları birbirinden ayrılmalıdır.

---

### 1.3 Uygulama güncelleme kontrolü fork adresine yöneltilmiş

**Dosya:** `src/OpenDriverUpdater.Infrastructure/Networking/GitHubUpdateService.cs`  
**Yaklaşık satır aralığı:** `RepoApiUrl` sabiti.

İncelenen adres:

```csharp
private const string RepoApiUrl = "https://api.github.com/repos/rossgalb/OpenDriverUpdater/releases/latest";
```

Bu değişiklik, uygulamanın sürüm kontrolünü `rossgalb/OpenDriverUpdater` deposuna yönlendiriyor. Projenin resmî sürüm kaynağı `OpenDriverUpdater/OpenDriverUpdater` ise bu, güncelleme kaynağının istenmeden değiştirilmesi anlamına gelir.

**Sınıflandırma:** Resmî kaynak doğrulanmadan kesin hata olarak **etiketlenmemelidir**. Ancak daha önce geçmemiş ve beklenmedik bir depo adresine gidilmesi **önemli bir bulgu**dur.

**Öneri:** Resmî sürüm deposunu proje sahibi doğrulaması gerekmektedir. Forkun güncelleme kaynağı olarak kullanılması bilinçli ve yetkili bir karar değilse resmî depo adresi korunmalıdır.

---

## 2. Test ve doğrulama gerektiren riskler

### 2.1 Winget güncelleme sonucu yalnızca çıkış koduyla başarılı sayılıyor

**Dosya:** `src/OpenDriverUpdater.Infrastructure/Software/WingetSoftwareUpdateService.cs`  
**Yaklaşık satır aralığı:** `UpdateAsync` metodundaki `result.ExitCode == 0` kontrolü.

Çıkış kodu `0` olduğunda işlem başarılı olarak raporlanıyor. Bu, tek başına kurulu sürümün beklenen sürüm olduğunu kanıtlamayabilir. Test yapılmadan kesin bir hata iddiası yapmak doğru olmaz.

**Sınıflandırma:** Test ve doğrulama gerektiren **risk**dir.

**Öneri:** Başarılı ve başarısız çıkış kodları, `stdout`, `stderr`, iptal ve hata senaryoları için testler ekleyin. Uygun olduğu durumlarda güncelleme sonrasında kurulu sürümün doğrulanmasını değerlendirin.

---

### 2.2 Winget tablo ayrıştırıcısının farklı çıktılara dayanıklılığı

**Dosya:** `src/OpenDriverUpdater.Core/Software/WingetTableParser.cs`

Ayrıştırıcı, tablo başlıklarına ve sütun konumlarına dayanıyorsa farklı dil ayarları, kısaltılmış değerler, Unicode karakterleri veya winget sürümleri yanlış ayrıştırmaya neden olabilir. Test yapılmadan kesin hata iddiası yapmak doğru olmaz.

**Sınıflandırma:** Test ve doğrulama gerektiren **risk**tir.

**Öneri:** İngilizce ve Türkçe örnekler, uzun/kısaltılmış adlar, eksik sütunlar ve bozuk ya da belirsiz satırlar için birim testleri ekleyin. Belirsiz girdilerde yanlış paket kimliği veya sürüm tahmin etmek yerine kaydı reddetmek tercih edilmelidir.

---

### 2.3 .NET 11 hedefi ve WinUI 3 uyumluluğu

**Dosyalar:** `global.json`, proje dosyaları, CI dosyaları ve test projeleri.

`.NET 11` hedefinin kullanılması tek başına hata kanıtı değildir; ancak hedef framework, Windows App SDK/WinUI 3 bağımlılıkları ve CI ortamı birlikte doğrulanmalıdır. Test edilmeden uyumluluk varsayımı yapılmamalıdır.

**Sınıflandırma:** Test ve doğrulama gerektiren **risk**tir.

**Öneri:** Temiz bir Windows ortamında restore, build ve test işlemlerini çalıştırın; kullanılan SDK sürümünü ve sonuçları CI'da görünür kılın. Başarılı derleme ve test kanıtları olmadan uyumluluk kabul edilmez.

---

## 3. Birleştirme kararı

**Önerilen karar: Request changes (değişiklik istenmeli).**

Birleştirmeden önce en azından aşağıdaki konular açıklıklara kavuşturulmalıdır:

- Uygulamanın resmî güncelleme kaynağı doğrulanmalı.
- `TrustScore` değeri olmayan sürücü önerileri için güven politikası tanımlanmalı ve test edilmeli.
- Geri yükleme noktası oluşturulamadığında kurulumun güvenli davranışı belirlenmeli.
- Winget güncelleme akışı ve tablo ayrıştırıcısı için test kanıtları sunulmalı.
- .NET 11 hedefi, WinUI 3/Windows App SDK ve CI ile birlikte doğrulanmalı.

**Not:** Bu rapor, inceleme önerisidir. GitHub üzerinde resmî bir `Request changes` incelemesi gönderildiği anlamına gelmez. Testler bu inceleme kapsamında çalıştırılmamıştır ve bulguların kesin satır numaraları ayrıca doğrulanmalıdır.

# OpenDriverUpdater v2.0.3 Release Documentation

## 📦 Release Süreci

### Ön Koşullar
1. **GitHub CLI** (`gh`) kurulu: https://cli.github.com/
2. Kimlik doğrulama: `gh auth login`
3. **Git** kurulu ve repo klone edilmiş

### Hızlı Başlatma

```cmd
cd D:\Games\Projeler\OpenDriverUpdater
scripts\create-release-v2.0.3.bat
```

### Script Komutları

| Komut | Açıklama |
|-------|----------|
| `create-release-v2.0.3.bat` | Tam otomatik: build, tag, CI, download |
| `create-release-v2.0.3.bat --download` | Sadece indir (build yok) |
| `create-release-v2.0.3.bat --skip-build` | Build'i atla, sadece CI'den al |
| `create-release-v2.0.3.bat --help` | Yardım mesajı |

### Çalışma Aşamaları

| Adım | İşlem | Süre |
|------|-------|------|
| 1 | `dotnet restore/build/test` | 30-60s |
| 2 | `git tag v2.0.3` + push | 5-10s |
| 3 | GitHub Actions bekleme | 2-5 dakika |
| 4 | Artifact indirme | 10-30s |

### Çıktı Dosyaları

```
release-2.0.3/
├── OpenDriverUpdater-2.0.3-win-x64.exe  # Windows CLI + App
├── odu-2.0.3-linux-x64.tar.gz            # Linux CLI
├── SHA256SUMS.txt                         # Doğrulama hash'leri
└── README.md (bu dosya)
```

### Hash Doğrulama

**Windows:**
```cmd
certutil -hashfile OpenDriverUpdater-2.0.3-win-x64.exe SHA256
```

**Linux/Mac:**
```bash
sha256sum -c SHA256SUMS.txt
```

### Manuel Yöntem

```bash
# 1. Commit sonrası tag oluştur
git tag v2.0.3 -m "OpenDriverUpdater v2.0.3"
git push origin v2.0.3

# 2. GitHub'da release sayfasını kontrol et
# https://github.com/OpenDriverUpdater/OpenDriverUpdater/releases/tag/v2.0.3

# 3. Dosyaları indir
gh release download v2.0.3
```

### Hata Çözümü

| Hata | Çözüm |
|------|-------|
| "GitHub CLI not found" | `winget install GitHub.cli` |
| "Bad credentials" | `gh auth login` yap |
| "Action failed" | https://github.com/OpenDriverUpdater/OpenDriverUpdater/actions loglarını kontrol et |
| "Timeout" | Script'in bekleme süresini uzat

## 🔐 Kod İmzalama

Release imzalı olmak isterse GitHub repo ayarlarına:
- `WIN_CERT_PFX_BASE64` secret'ı
- `WIN_CERT_PASSWORD` secret'ı

eklemelisiniz. Aksi takdirde prerelease olarak işaretlenecek.

## 📊 CI Workflow Detayları

- **Build**: `build.yml` workflow'u otomatik çalışır
- **Platform**: Windows (win-x64), Linux (linux-x64)
- **Test**: `dotnet test` başarısız olursa release durdurulur
- **Assets**: 3 dosya (exe, tar.gz, SHA256SUMS.txt)

## 🎯 Sürüm Değişiklikleri (v2.0.3)

### 🐛 Bug Düzeltmeleri
- **SoftwareItemViewModel crash'ini düzelt**: `UpdateStatusText` özelliği artık güvenli null kontrolü ile geliştirildi. `App.HasUpdate` ifadesindeki olası çakışmayı önledik.
- **CI signing sorununu çöz**: `WIN_CERT_PASSWORD` secret'ı kontrol edilmediği için imzalama işlemi başarısız olmuştu. Şimdi hem `WIN_CERT_PFX_BASE64` hem de `WIN_CERT_PASSWORD` secret'ları eksikse release imzasız olarak oluşturuluyor.

### 🔧 Kod İyileştirmeleri
- `UpdateStatusText` ternary ifadesi property getter'ına dönüştürüldü (daha okunabilir)
- `NeedsUpdate`, `CanUpdate`, `SourceText` özelliklerine null güvenliği eklendi
- `UpdateAsync` metoduna ilk sefer null App kontrolü eklendi

(Release notları GitHub'da otomatik oluşturulur - `gh release create` ile `--generate-notes`)
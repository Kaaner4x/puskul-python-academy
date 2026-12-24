# 🐍 Püskül Python Akademi

**Püskül Python Akademi**, 5–8. sınıf öğrencilerine gerçek Python 3 karar yapılarını (`if`, `if / else`, `if / elif / else`, `İç İçe if`) klavyesiz, koordinatsız **Yol Ayrımı (PathFork)** sahnesi üzerinde öğreten ve **V1 (Parçalı Özet Videolar)** ile **V2 (Tek Video)** yaklaşımlarını karşılaştıran **ASP.NET Core (.NET 10) N-Tier MVC** eğitim ve araştırma platformudur.

## ✨ Özellikler

- **V1 (`/v1`) & V2 (`/v2`) Deneysel Sürümler:**
  - **Versiyon 1 (`/v1`):** Her temel görevden önce o konunun kendi özet videosu açılır (4 özet video).
  - **Versiyon 2 (`/v2`):** Görev 1 başında tüm 4 konuyu anlatan tek bir eğitim videosu açılır.
  - Her iki versiyonda birebir aynı sorular kullanılır; video izleme süresi ve atlama davranışı telemetriye kaydedilir.
- **6 Görevlik `if` Karar Yapıları Müfredatı (`/Akademi`):**
  1. `sadece-if` — Sadece `if`
  2. `if-else` — `if` ve `else`
  3. `if-elif-else` — `if`, `elif` ve `else`
  4. `ic-ice-if` — İç İçe `if`
  5. `karma-degerlendirme-1` — Karma Değerlendirme I (Anlam sözlüğü kapalı)
  6. `karma-degerlendirme-2` — Karma Değerlendirme II (Final + Sertifika)
  - Tüm karşılaştırma operatörleri (`>`, `<`, `==`, `!=`, `>=`, `<=`) eşit sayıda (ikişer kez) yer alır.
- **Yönetici Paneli (`/Admin/Giris` → `/Admin/Panel`):** Yalnızca doğrudan URL ile erişilir; V1 vs V2 video/başarı kıyaslaması, sınıf/alan grupları ve 6 sekmeli anonim (KVKK uyumlu) `.xlsx` Excel dışa aktarımı sunar.

## 🎬 Eğitim Videolarını Ekleme

`src/ProjectA.Web/appsettings.json` içindeki `LessonVideos` bölümüne yerel MP4 yolu (`/videos/v1-if.mp4`) **veya** YouTube linki (`https://youtu.be/...`) eklemeniz yeterlidir (boş bırakıldığında yer tutucu oynatıcı gösterilir):

```json
"LessonVideos": {
  "V1": {
    "Task1": "",
    "Task2": "",
    "Task3": "",
    "Task4": ""
  },
  "V2": {
    "Combined": ""
  }
}
```

## 🏛️ Proje Mimarisi & Veritabanı

```text
ProjectA.Web → ProjectA.Services → ProjectA.Data → ProjectA.Domain
```

- **Canlı Ortam (Production):** Yalnızca **Neon PostgreSQL (`DATABASE_URL`)** kullanılır; `DATABASE_URL` tanımlı değilse uygulama fail-closed olarak başlamaz.
- **Yerel & Çevrimdışı Testler:** Geliştirme ve otomatik testlerde `DATABASE_URL` yoksa geçici SQLite yedeği kullanılır.

## 🚀 Kurulum ve Doğrulama

```powershell
# Derleme, dahili .NET testleri ve xUnit entegrasyon testleri
dotnet build project-a.sln -c Release --no-restore --nologo -m:1 /p:UseSharedCompilation=false
dotnet src/ProjectA.Web/bin/Release/net10.0/ProjectA.Web.dll --test
dotnet test tests/ProjectA.IntegrationTests/ProjectA.IntegrationTests.csproj -c Release --no-build

# Python müfredat, operatör dengesi, video oynatıcı ve bitiş testleri
node tests/verify-python-questions.mjs
```

### Sağlık ve SEO Uçları
- `GET /health/live` — Süreç canlılık kontrolü (`Dockerfile` `--healthcheck`)
- `GET /health/ready` — Müfredat ve veritabanı hazırlık kontrolü
- `GET /sitemap.xml` — Dinamik XML site haritası

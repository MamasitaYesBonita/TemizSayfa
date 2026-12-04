# Yayınlama rehberi (depo sahibi için)

## İlk kurulum

1. **Android imza anahtarı oluştur** (bir kez; bilgisayarında Java/keytool gerekir):
   ```bash
   keytool -genkeypair -keystore temizsayfa.keystore -alias temizsayfa -keyalg RSA -keysize 2048 -validity 20000 -dname "CN=Temiz Sayfa"
   ```
   - Bu dosyayı ve şifresini **güvenli bir yerde sakla, depoya koyma.** Kaybedersen kullanıcılar güncellemeyi yükleyemez.
2. **GitHub gizli değişkenleri:** Depo > Settings > Secrets and variables > Actions > **New repository secret**:

   | Ad | Değer |
   |---|---|
   | `ANDROID_KEYSTORE_BASE64` | Anahtar dosyasının base64 hali (PowerShell: `[Convert]::ToBase64String([IO.File]::ReadAllBytes("temizsayfa.keystore"))`) |
   | `ANDROID_KEYSTORE_PASSWORD` | Anahtar deposu şifresi |
   | `ANDROID_KEY_ALIAS` | `temizsayfa` |
   | `ANDROID_KEY_PASSWORD` | Anahtar şifresi (genelde aynı) |

3. **İki adımlı doğrulamayı** GitHub hesabında aç (SignPath için de şart).

## Yeni sürüm çıkarmak

1. Sürüm numaralarını artır:
   - `windows/TemizSayfa.csproj` → `<Version>` ve `windows/Common.cs` → `Version`
   - `android/app/build.gradle` → `versionCode` (+1) ve `versionName`; `android/app/src/main/java/org/temizsayfa/app/BuildInfo.java`
2. Değişiklikleri gönder, sonra GitHub'da **Releases** > **Draft a new release** > yeni etiket (ör. `v1.0.1`) > **Publish**.
   Etiket oluşunca **Actions** iki programı derler ve sürüme ekler (5-10 dakika).

## Windows kod imzalama (ücretsiz)

İlk sürüm yayınlandıktan sonra [signpath.org](https://signpath.org) üzerinden açık kaynak başvurusu yap. Onaylanınca SignPath'in GitHub Actions adımı `release.yml`'ye eklenir. Şartlar: OSI lisansı (MIT ✓), otomatik derleme (✓), iki adımlı doğrulama, en az bir yayınlanmış sürüm.

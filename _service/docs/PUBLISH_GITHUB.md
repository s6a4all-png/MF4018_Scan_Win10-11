# Как выложить MF4018 Free Scan на публичный GitHub

git на этом компьютере **не установлен**, поэтому самый простой путь — загрузить файлы через сайт GitHub, вообще без командной строки.

---

## Шаг 0. Подготовить папку для выгрузки

Рабочую папку `MF4018_FreeScan` трогать не надо — чтобы она оставалась чистой, сделайте отдельную папку-отправку, например на Рабочем столе:

```
MF4018_FreeScan_PUBLISH\
    MF4018_Scan.exe
    _service\
        README.md
        LICENSE
        build.cmd
        UsbResetHelper.exe
        src\
            CropForm.cs
            GuiApp.cs
            ImageOutput.cs
            ImageTools.cs
            PixmaIclass.cs
            ScanJob.cs
            UsbResetHelper.cs
            UsbResetHelper.exe.manifest
            UsbScanTransport.cs
        docs\
            КАК_ПОЛЬЗОВАТЬСЯ.md
            PUBLISH_GITHUB.md
```

Папка `_service` в репозитории должна остаться **скрытой** (так же, как на компьютере). `MF4018_Scan.exe` ищет помощника именно по пути `_service\UsbResetHelper.exe`.

Откуда брать файлы:

- `MF4018_Scan.exe` — из корня `MF4018_FreeScan`;
- всё остальное (включая `_service\UsbResetHelper.exe`) — из скрытой папки `MF4018_FreeScan\_service`.

Чтобы увидеть `_service` в Проводнике: **Вид → Показать → Скрытые элементы**. Можно также просто вписать путь `C:\Users\anton\Documents\default_project\MF4018_FreeScan\_service` в адресную строку Проводника.

**Не выкладывайте** отсканированные документы и фотографии из `Рабочий стол\MF4018_Scans` — это личные файлы.

---

## Шаг 1. Создать репозиторий

1. Откройте https://github.com и войдите в аккаунт.
2. Нажмите зелёную кнопку **New** → **New repository** (или `+` в правом верхнем углу).
3. Заполните:
   - **Repository name:** `MF4018_FreeScan`
   - **Description:** `Бесплатный сканер для Canon MF4018/MF4010 на Windows 11: через usbscan.sys, без VueScan и без замены драйвера`
   - Выберите **Public**.
4. **Не ставьте галочки** «Add a README file», «Add .gitignore», «Choose a license» — мы загрузим свои файлы.
5. Нажмите **Create repository**.

---

## Шаг 2. Загрузить файлы

1. На странице нового репозитория найдите ссылку **uploading an existing file** (или **Add file → Upload files**).
2. Перетащите в область загрузки **содержимое** папки `MF4018_FreeScan_PUBLISH` — то есть `MF4018_Scan.exe` и папку `_service` со всем её содержимым. Саму папку `MF4018_FreeScan_PUBLISH` целиком перетаскивать не нужно.
3. Внизу в поле **Commit message** напишите:

   ```
   Initial release: free MF4018/MF4010 scanner GUI
   ```

4. Нажмите **Commit changes**.
5. Обновите страницу репозитория: внизу должен появиться текст из `README.md`, а справа — ссылка `License: MIT`.

Адрес репозитория будет таким:

```
https://github.com/ВАШ_ЛОГИН/MF4018_FreeScan
```

---

## Шаг 3. Сделать Release, чтобы было удобно скачивать

1. На странице репозитория справа нажмите **Releases** → **Create a new release**.
2. Заполните:
   - **Choose a tag:** `v1.0` (создаётся автоматически)
   - **Release title:** `MF4018 Free Scan 1.0`
3. В поле описания вставьте:

   ```markdown
   Бесплатный сканер для Canon MF4018 / MF4010 на Windows 10/11.

   Родной WIA/TWAIN на Windows 11 зависает, VueScan платный. Программа говорит с железом напрямую через штатный `usbscan.sys` и открытый протокол SANE `pixma`. Драйвер печати не трогается.

   Как пользоваться: распакуйте/скачайте `MF4018_Scan.exe`, запустите его, положите лист на стекло, закройте крышку и нажмите зелёную кнопку. Есть режимы для старых фотографий без белых полей и выбор области по предпросмотру. Формат файла — JPG (по умолчанию), PDF или PNG.

   Если сканер застынет, сначала выключите и снова включите МФУ кнопкой питания. Программа также предложит перезапустить только USB-интерфейс сканера (один запрос Windows «Да») — без перезагрузки компьютера и без выдергивания кабеля.

   Подробная инструкция в `_service/docs/КАК_ПОЛЬЗОВАТЬСЯ.md`.

   SHA-256 `MF4018_Scan.exe`:
   `E57E2BF3687679E7427CA0822E70A615940E225F54C301E60E18154C5F01AA81`
   ```

4. Перетащите `MF4018_Scan.exe` в область **Drop binaries here** (или нажмите **Attach binaries**).
5. Нажмите **Publish release**.

Прямая ссылка на скачивание будет такой:

```
https://github.com/ВАШ_ЛОГИН/MF4018_FreeScan/releases/download/v1.0/MF4018_Scan.exe
```

---

## Шаг 4. Проверить результат

1. Откройте страницу репозитория — README должен отображаться.
2. Откройте Release — рядом с описанием должен быть вложенный `MF4018_Scan.exe`.
3. Скачайте exe и проверьте хеш в PowerShell:

   ```powershell
   Get-FileHash "C:\Users\anton\Downloads\MF4018_Scan.exe" -Algorithm SHA256
   ```

   Хеш должен совпасть с указанным в Release.

### Про предупреждение Windows

Программа **не подписана** сертификатом, поэтому Windows Defender может показать «Этот файл может угрожать компьютеру». Это нормально для самосборных exe без платного сертификата. Нажмите **Подробнее** → **Всё равно запустить**.

Хеш выше актуален для текущей сборки. Если вы пересоберёте программу через `build.cmd`, пересчитайте хеш заново:

```powershell
Get-FileHash "C:\Users\anton\Documents\default_project\MF4018_FreeScan\MF4018_Scan.exe" -Algorithm SHA256
```

и обновите описание Release.

---

## Необязательно: загрузка через Git

Если потом захотите пользоваться Git, установите **Git for Windows** с https://git-scm.com/download/win , затем в папке `MF4018_FreeScan_PUBLISH` выполните:

```cmd
git init
git add .
git commit -m "Initial release"
git branch -M main
git remote add origin https://github.com/ВАШ_ЛОГИН/MF4018_FreeScan.git
git push -u origin main
```

Но для одной публикации веб-загрузки достаточно.

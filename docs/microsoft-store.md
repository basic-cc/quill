# Publishing Quill on the Microsoft Store

Quill ships to the Store as an **MSIX package**. Microsoft signs it after certification, so Store installs never show
a SmartScreen warning, and nobody has to buy a code-signing certificate. Registration is free for individual developers.

The GitHub installer (`Quill-Setup-*.exe`) keeps working as before. The Store version differs in three ways:

- **Updates come from the Store.** It never checks GitHub or offers a download (Store policy forbids that).
- **Explorer thumbnails and the preview pane** are registered by the package manifest instead of by Quill at launch.
- **Uninstalling removes its settings and search index** (Windows keeps a packaged app's app data with the package).
  Notes in `Documents\Quill` and backups are never touched, and both versions read the same notes.

## How the package is built

`.github/workflows/store.yml` runs on every `v*` tag (alongside the GitHub release), on demand from
**Actions > Microsoft Store > Run workflow**, and on pull requests that touch the packaging. It:

1. Builds Quill for x64 and ARM64 with `-p:WindowsPackageType=MSIX`, using `src/Quill.App/Package.appxmanifest`.
2. Signs a throwaway copy of the x64 package with a self-signed certificate, installs it, and checks that Quill starts.
3. Bundles both into **`Quill_<version>.msixbundle`**, uploaded as the run's `Quill-Microsoft-Store` artifact.

The version comes from the tag (`v1.2.0` becomes `1.2.0.0`). Every Store submission needs a higher version than the last.

## One-time setup (Rohan)

1. **Create the developer account.** Go to <https://storedeveloper.microsoft.com>, sign in with your personal Microsoft
   account, and choose **Individual**. Verify your identity with a government ID and a selfie. No fee and no credit card.
2. **Reserve the name.** In [Partner Center](https://partner.microsoft.com/dashboard/apps-and-games/overview), choose
   **New product > MSIX or PWA app** and reserve **Quill**. If it's taken, try `Quill Notes` and tell Claude, because the
   display name in `Package.appxmanifest` has to match.
3. **Copy the package identity into GitHub.** In Partner Center, open the app, then **Product management > Product
   identity**. In GitHub, open **Settings > Secrets and variables > Actions > Variables** and add three repository variables:

   | Variable | Value from Product identity |
   | --- | --- |
   | `STORE_IDENTITY_NAME` | Package/Identity/Name |
   | `STORE_PUBLISHER` | Package/Identity/Publisher (starts with `CN=`) |
   | `STORE_PUBLISHER_DISPLAY_NAME` | Package/Properties/PublisherDisplayName |

4. **Build the package.** Run **Actions > Microsoft Store > Run workflow** on `main` for a test package, or push a new
   tag (for example `v1.0.1`) for the real one. Download the `Quill-Microsoft-Store` artifact and unzip it to get
   `Quill_<version>.msixbundle`.

## First submission (Rohan)

In Partner Center, open Quill and choose **Start submission**. Fill in each section:

- **Pricing and availability:** Free. All markets is fine.
- **Properties:** Category **Productivity**. Privacy policy URL:
  `https://github.com/basic-cc/quill/blob/main/docs/privacy.md`. Website `https://github.com/basic-cc/quill`.
  Support contact `https://github.com/basic-cc/quill/issues`. Under system requirements, tick **Pen** as recommended.
- **Age ratings:** answer the questionnaire. Quill has no user-to-user communication, no purchases and no
  user-generated content shared with others, so it should come out as 3+ / Everyone.
- **Packages:** upload `Quill_<version>.msixbundle`. Device families: **Windows 10/11 Desktop** only.
  If asked why the app needs **runFullTrust**, paste the text under "Capability justification" below.
- **Store listings > English (United States):** paste the text under "Store listing" below and add screenshots.
  You need at least one, 1366 x 768 or larger. Take 3 to 5 on the Surface Pro with **Win + Shift + S**: a page mixing
  typing and handwriting, the lasso converting ink to text, the Home page, and dark mode.
- **Submission options:** leave the default, publish as soon as it passes certification.

Then **Submit to the Store**. Certification usually takes from a few hours to three business days. Partner Center
emails you if something fails, with the policy number and the reason.

## Later releases

Push a tag as usual. When `store.yml` finishes, download the new bundle, open Partner Center, choose **Update** on
the existing submission, replace the package under **Packages**, and submit. The listing text carries over.

---

## Store listing

**Product name:** Quill

**Short description** (up to 270 characters):

> Stylus and text hybrid notes. Type, then pick up the pen and write on the same page, with no mode switch. Handwriting
> is searchable, ink converts to text, and your notes are plain files on your PC. No account, no sync service, no telemetry.

**Description:**

> Quill is a notebook for Windows where typing and handwriting live on the same page.
>
> Type by default. When the pen touches the page, it writes: below a block, between blocks, or right over your text.
> Drawing areas open where the pen lands and grow as you write. There's no mode to switch and no separate canvas to open.
>
> REAL PEN SUPPORT
> Pressure, the eraser end, and the barrel button for straight lines and the lasso. Fingers scroll instead of scribbling.
> Ballpoint, fountain pen, pencil and highlighter, plus lines and shapes.
>
> HANDWRITING YOU CAN FIND
> Ink is recognised in the background, so search finds handwritten words too. Lasso any writing to turn it into text.
>
> STRUCTURE WHEN YOU WANT IT
> Notebooks, folders and pages. Headings, lists, checklists, quotes, code, LaTeX math, images and drawings. Type / for a
> quick menu, or use the formatting bar for fonts, colours, highlights, links and alignment.
>
> YOUR NOTES ARE FILES
> Each page is a .quillnote file in Documents\Quill, with a picture of the page as its thumbnail in File Explorer.
> Copy them, back them up or sync them with any service you like. Markdown import and export, vector PDF export, and
> PDF import to annotate.
>
> LOCAL AND PRIVATE
> No account, no ads, no telemetry. Daily zip backups to any folder you choose.
>
> Quill is free and open source (GPL-3.0): https://github.com/basic-cc/quill

**Features** (one per line in Partner Center):

- Type and handwrite on the same page with no mode switch
- Pressure, eraser end and barrel button support
- Searchable handwriting and lasso to convert ink to text
- Notebooks, folders, headings, checklists, code and LaTeX math
- Pages are .quillnote files with File Explorer thumbnails
- Markdown import and export, PDF export, PDF import to annotate
- Daily zip backups, no account and no telemetry

**Search terms** (up to 7): `notes`, `notebook`, `handwriting`, `stylus`, `pen`, `ink`, `markdown`

**Copyright:** © 2026 basic-cc

## Capability justification

> Quill is a desktop (Win32) app packaged with MSIX. It needs runFullTrust to run as a regular desktop app: it saves
> notes as files in the user's Documents folder, which the user can browse and sync, and it provides File Explorer
> thumbnails and preview pane support for its .quillnote files.

"""Packages the extension as a .vsix (no npm/vsce needed). Usage: python build-vsix.py"""
import json
import re
import zipfile
from pathlib import Path

ROOT = Path(__file__).parent
FILES = ["package.json", "extension.js", "README.md", "CHANGELOG.md", "LICENSE", "helper/Ampel.cs"]

pkg = json.loads((ROOT / "package.json").read_text(encoding="utf-8"))
out = ROOT / f"{pkg['name']}-{pkg['version']}.vsix"

# The images in docs/ are not packaged, and relative links do not work on the extension's page in
# VS Code. Like vsce, point them to GitHub: images to the release tag's files, so the page shows
# the images of this version (they load once the tag v<version> is pushed), links to the repository.
repo = re.sub(r"\.git$", "", pkg["repository"]["url"])            # https://github.com/<owner>/<repo>
raw = repo.replace("https://github.com/", "https://raw.githubusercontent.com/") + f"/v{pkg['version']}/"


def readme_for_vsix():
    text = (ROOT / "README.md").read_text(encoding="utf-8")
    text = re.sub(r'(\]\(|src="|srcset=")(docs/)', lambda m: m.group(1) + raw + m.group(2), text)
    text = text.replace("](../../releases)", f"]({repo}/releases)")
    text = text.replace("](LICENSE)", f"]({repo}/blob/v{pkg['version']}/LICENSE)")
    left = re.findall(r'\]\((?!https?:|#)[^)]*\)|(?:src|srcset)="(?!https?:)[^"]*"', text)
    if left:
        raise SystemExit(f"README.md has relative links that do not work in VS Code: {left}")
    return text

manifest = f"""<?xml version="1.0" encoding="utf-8"?>
<PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011" xmlns:d="http://schemas.microsoft.com/developer/vsx-schema-design/2011">
  <Metadata>
    <Identity Language="en-US" Id="{pkg['name']}" Version="{pkg['version']}" Publisher="{pkg['publisher']}" />
    <DisplayName>{pkg['displayName']}</DisplayName>
    <Description xml:space="preserve">{pkg['description']}</Description>
    <Properties>
      <Property Id="Microsoft.VisualStudio.Code.Engine" Value="{pkg['engines']['vscode']}" />
      <Property Id="Microsoft.VisualStudio.Code.ExtensionKind" Value="{','.join(pkg['extensionKind'])}" />
    </Properties>
  </Metadata>
  <Installation>
    <InstallationTarget Id="Microsoft.VisualStudio.Code" />
  </Installation>
  <Dependencies />
  <Assets>
    <Asset Type="Microsoft.VisualStudio.Code.Manifest" Path="extension/package.json" Addressable="true" />
  </Assets>
</PackageManifest>
"""

content_types = """<?xml version="1.0" encoding="utf-8"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
  <Default Extension=".json" ContentType="application/json" />
  <Default Extension=".js" ContentType="application/javascript" />
  <Default Extension=".ps1" ContentType="text/plain" />
  <Default Extension=".md" ContentType="text/markdown" />
  <Default Extension=".vsixmanifest" ContentType="text/xml" />
</Types>
"""

with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
    z.writestr("extension.vsixmanifest", manifest)
    z.writestr("[Content_Types].xml", content_types)
    for f in FILES:
        if f == "README.md":
            z.writestr("extension/README.md", readme_for_vsix())
        elif (ROOT / f).exists():
            z.write(ROOT / f, f"extension/{f}")

print(out)

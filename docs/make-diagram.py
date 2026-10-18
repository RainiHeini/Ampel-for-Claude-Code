"""Generates docs/how-it-works-light.svg and docs/how-it-works-dark.svg. Usage: python docs/make-diagram.py"""
from pathlib import Path

THEMES = {
    "light": dict(text="#1f2328", muted="#59636e", box="#f6f8fa", stroke="#d0d7de", panel="#d0d7de",
                  accent="#0969da", pill="#e6e8eb", pillline="#c4c9cf"),
    "dark": dict(text="#e6edf3", muted="#9198a1", box="#161b22", stroke="#3d444d", panel="#3d444d",
                 accent="#4493f8", pill="#2d333b", pillline="#454c56"),
}
STATUS = ["#f5b400", "#e04040", "#30b050"]   # waiting, working, idle

TEMPLATE = """<svg xmlns="http://www.w3.org/2000/svg" width="900" height="350" viewBox="0 0 900 350" font-family="-apple-system, 'Segoe UI', Helvetica, Arial, sans-serif">
  <defs>
    <marker id="arrow" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="8" markerHeight="8" orient="auto-start-reverse">
      <path d="M0,1 L9,5 L0,9 z" fill="{accent}"/>
    </marker>
  </defs>

  <!-- Sources: remote and local sessions, each optional -->
  <rect x="20" y="20" width="300" height="128" rx="12" fill="none" stroke="{panel}" stroke-dasharray="6 5"/>
  <text x="36" y="44" font-size="13" fill="{muted}"><tspan font-weight="600">Remote machines</tspan>  ·  SSH, WSL, containers</text>
  <rect x="40" y="58" width="260" height="58" rx="8" fill="{box}" stroke="{stroke}"/>
  <text x="170" y="82" font-size="14" font-weight="600" fill="{text}" text-anchor="middle">Claude Code sessions</text>
  <text x="170" y="102" font-size="12" fill="{muted}" text-anchor="middle" font-family="ui-monospace, Consolas, monospace">~/.claude/sessions/*.json</text>
  <text x="40" y="136" font-size="11" fill="{muted}">read through VS Code's existing remote connection</text>

  <rect x="20" y="168" width="300" height="128" rx="12" fill="none" stroke="{panel}" stroke-dasharray="6 5"/>
  <text x="36" y="192" font-size="13" fill="{muted}"><tspan font-weight="600">Local workspaces</tspan>  ·  on this PC</text>
  <rect x="40" y="206" width="260" height="58" rx="8" fill="{box}" stroke="{stroke}"/>
  <text x="170" y="230" font-size="14" font-weight="600" fill="{text}" text-anchor="middle">Claude Code sessions</text>
  <text x="170" y="250" font-size="12" fill="{muted}" text-anchor="middle" font-family="ui-monospace, Consolas, monospace">~/.claude/sessions/*.json</text>
  <text x="40" y="284" font-size="11" fill="{muted}">read directly</text>

  <text x="170" y="324" font-size="12" fill="{muted}" text-anchor="middle">local and/or remote, any number of VS Code windows</text>

  <!-- Windows PC -->
  <rect x="350" y="20" width="540" height="276" rx="12" fill="none" stroke="{panel}" stroke-dasharray="6 5"/>
  <text x="366" y="44" font-size="13" font-weight="600" fill="{muted}">Your Windows PC</text>

  <rect x="376" y="114" width="168" height="88" rx="8" fill="{box}" stroke="{accent}" stroke-width="1.5"/>
  <text x="460" y="146" font-size="14" font-weight="600" fill="{text}" text-anchor="middle">Ampel extension</text>
  <text x="460" y="167" font-size="12" fill="{muted}" text-anchor="middle">in every VS Code window</text>
  <text x="460" y="185" font-size="12" fill="{muted}" text-anchor="middle">(runs locally)</text>

  <!-- status files: cylinder -->
  <path d="M582,130 a42,9 0 0,1 84,0 v58 a42,9 0 0,1 -84,0 z" fill="{box}" stroke="{stroke}"/>
  <path d="M582,130 a42,9 0 0,0 84,0" fill="none" stroke="{stroke}"/>
  <text x="624" y="164" font-size="13" font-weight="600" fill="{text}" text-anchor="middle">Status files</text>
  <text x="624" y="182" font-size="12" fill="{muted}" text-anchor="middle">per window</text>

  <rect x="708" y="108" width="162" height="100" rx="8" fill="{box}" stroke="{stroke}"/>
  <text x="789" y="134" font-size="14" font-weight="600" fill="{text}" text-anchor="middle">Taskbar helper</text>
  <rect x="730" y="146" width="118" height="22" rx="6" fill="{pill}"/>
  <rect x="739" y="152" width="10" height="10" rx="3" fill="{s0}"/>
  <line x1="769" y1="150" x2="769" y2="164" stroke="{pillline}"/>
  <rect x="778" y="152" width="10" height="10" rx="3" fill="{s1}"/>
  <line x1="808" y1="150" x2="808" y2="164" stroke="{pillline}"/>
  <rect x="817" y="152" width="10" height="10" rx="3" fill="{s2}"/>
  <text x="789" y="188" font-size="11" fill="{muted}" text-anchor="middle">flashing, sound, notifications</text>
  <text x="789" y="202" font-size="11" fill="{muted}" text-anchor="middle">settings window</text>

  <text x="620" y="262" font-size="12" fill="{muted}" text-anchor="middle">Every 1.5 s, read-only. Nothing is installed or changed on the servers.</text>

  <!-- arrows -->
  <path d="M300,87 C340,87 340,140 372,140" fill="none" stroke="{accent}" stroke-width="1.6" marker-end="url(#arrow)"/>
  <path d="M300,235 C340,235 340,176 372,176" fill="none" stroke="{accent}" stroke-width="1.6" marker-end="url(#arrow)"/>
  <path d="M544,158 L578,158" fill="none" stroke="{accent}" stroke-width="1.6" marker-end="url(#arrow)"/>
  <path d="M666,158 L704,158" fill="none" stroke="{accent}" stroke-width="1.6" marker-end="url(#arrow)"/>
</svg>
"""

out = Path(__file__).parent
for name, c in THEMES.items():
    svg = TEMPLATE.format(**c, s0=STATUS[0], s1=STATUS[1], s2=STATUS[2])
    (out / f"how-it-works-{name}.svg").write_text(svg, encoding="utf-8")
    print("written", f"how-it-works-{name}.svg")

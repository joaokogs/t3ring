// Writes the action symbols, the plugin icon and Logi's icon template: `node scripts/icons.mjs`.
import { mkdirSync, writeFileSync } from "node:fs";
import { join } from "node:path";

import { Resvg } from "@resvg/resvg-js";

const root = join(import.meta.dirname, "..");
const pkg = join(root, "src", "package");
const symbols = join(pkg, "actionsymbols");

const GLYPHS = {
	NewThreadCommand:
		'<path d="M9 4H6.5A2.5 2.5 0 0 0 4 6.5v11A2.5 2.5 0 0 0 6.5 20h11a2.5 2.5 0 0 0 2.5-2.5V15"/><path d="M18.6 4.8a1.6 1.6 0 0 1 2.2 2.2l-8 8-2.8.6.6-2.8 8-8z"/>',
	CommitCommand: '<path d="M5 13l5 5L20 6"/>',
	PushCommand: '<path d="M12 19V5M6 11l6-6 6 6M5 21h14"/>',
	CreatePullRequestCommand:
		'<circle cx="7" cy="6" r="2.4"/><circle cx="7" cy="18" r="2.4"/><circle cx="18" cy="18" r="2.4"/><path d="M7 8.4v7.2M18 15.6V12a4 4 0 0 0-4-4h-2"/><path d="M10.5 9.5L12.5 8l-2-1.5"/>',
	SettingsCommand: '<path d="M4 8h16M4 16h16"/><circle cx="9" cy="8" r="2.2"/><circle cx="15" cy="16" r="2.2"/>',
};

const symbol = (glyph) =>
	`<svg xmlns="http://www.w3.org/2000/svg" width="32" height="32" viewBox="0 0 32 32"><g transform="translate(4 4)" fill="none" stroke="white" stroke-width="2.1" stroke-linecap="round" stroke-linejoin="round">${glyph}</g></svg>\n`;

mkdirSync(symbols, { recursive: true });
mkdirSync(join(root, "assets"), { recursive: true });
for (const [name, glyph] of Object.entries(GLYPHS)) {
	writeFileSync(join(symbols, `Loupedeck.T3RingsPlugin.${name}.svg`), symbol(glyph));
}

// The app icon: a dark tile with a five-slot ring, in T3 Code's indigo.
const icon = `<svg xmlns="http://www.w3.org/2000/svg" width="256" height="256" viewBox="0 0 256 256">
<rect width="256" height="256" rx="56" fill="#101114"/>
<circle cx="128" cy="128" r="74" fill="none" stroke="#2A2C33" stroke-width="10"/>
${[0, 1, 2, 3, 4]
	.map((index) => {
		const angle = (index / 5) * Math.PI * 2 - Math.PI / 2;
		return `<circle cx="${(128 + Math.cos(angle) * 74).toFixed(1)}" cy="${(128 + Math.sin(angle) * 74).toFixed(1)}" r="17" fill="#7C8CF8"/>`;
	})
	.join("\n")}
<circle cx="128" cy="128" r="26" fill="#101114" stroke="#7C8CF8" stroke-width="9"/>
</svg>`;

const png = new Resvg(icon, { fitTo: { mode: "width", value: 256 } }).render().asPng();
writeFileSync(join(pkg, "metadata", "Icon256x256.png"), png);
writeFileSync(join(root, "assets", "icon.svg"), `${icon}\n`);

// A neutral template Logi uses when an action has no symbol of its own.
writeFileSync(
	join(pkg, "metadata", "DefaultIconTemplate.ict"),
	`${JSON.stringify(
		{
			backgroundColor: 4278190080,
			items: [
				{
					image: "",
					imageFileName: null,
					imageColor: 4294967295,
					imageRotation: "None",
					isVisible: true,
					itemType: "Image",
					area: { x: 0, y: 0, width: 100, height: 100 },
				},
			],
		},
		null,
		2,
	)}\n`,
);

console.log("wrote action symbols, icon.png and the icon template");

// Builds the Logitech plugin in Release and packs it: `npm run pack` writes dist/T3Rings.lplug4.
// Needs the .NET 10 SDK and LogiPluginTool (`dotnet tool install --global LogiPluginTool`).
// Override either with DOTNET or LOGIPLUGINTOOL when they are not on PATH.
import { execFileSync } from "node:child_process";
import { existsSync, mkdirSync, rmSync } from "node:fs";
import { join } from "node:path";

const root = join(import.meta.dirname, "..");
const project = join(root, "src", "T3RingsPlugin.csproj");
const release = join(root, "build", "Release");
const output = join(root, "dist", "T3Rings.lplug4");

const run = (command, args) =>
	execFileSync(command, args, { cwd: root, stdio: "inherit", shell: process.platform === "win32" && command.endsWith(".cmd") });

const dotnet = process.env.DOTNET ?? "dotnet";
const logiTool = process.env.LOGIPLUGINTOOL;

const tool = (args) => {
	if (logiTool) {
		if (logiTool.endsWith(".dll")) run(dotnet, [logiTool, ...args]);
		else run(logiTool, args);
		return;
	}
	run("logiplugintool", args);
};

rmSync(release, { recursive: true, force: true });
// The icons and profiles come from the same glyphs as the C# faces; regenerate them so a pack
// never ships a stale symbol or an old ring preview.
run(process.execPath, ["scripts/icons.mjs"]);
run(process.execPath, ["scripts/profile.mjs"]);
run(dotnet, ["build", project, "-c", "Release"]);
if (!existsSync(release)) {
	console.error(`The build didn't produce ${release}.`);
	process.exit(1);
}

mkdirSync(join(root, "dist"), { recursive: true });
tool(["pack", release, output]);
tool(["verify", output]);
if (process.argv.includes("--install")) {
	tool(["install", output]);
}

console.log(`packed ${output}`);

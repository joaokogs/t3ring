// Builds the plugin in Release: `npm run build`. Honors DOTNET when the SDK is not on PATH.
import { execFileSync } from "node:child_process";
import { join } from "node:path";

const root = join(import.meta.dirname, "..");
const dotnet = process.env.DOTNET ?? "dotnet";
execFileSync(dotnet, ["build", join(root, "src", "T3RingsPlugin.csproj"), "-c", "Release"], {
	cwd: root,
	stdio: "inherit",
	shell: process.platform === "win32" && dotnet.endsWith(".cmd"),
});

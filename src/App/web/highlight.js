// Loaded on demand when a rendered document contains a fenced code block with a language.
// The grammars are starry-night's common set plus PowerShell, vendored under vendor/starry-night/lang.
import { createStarryNight } from "./vendor/starry-night/lib/index.js";
import grammar1 from "./vendor/starry-night/lang/source.c.js";
import grammar2 from "./vendor/starry-night/lang/source.c++.js";
import grammar3 from "./vendor/starry-night/lang/source.cs.js";
import grammar4 from "./vendor/starry-night/lang/source.css.js";
import grammar5 from "./vendor/starry-night/lang/source.css.less.js";
import grammar6 from "./vendor/starry-night/lang/source.css.scss.js";
import grammar7 from "./vendor/starry-night/lang/source.diff.js";
import grammar8 from "./vendor/starry-night/lang/source.go.js";
import grammar9 from "./vendor/starry-night/lang/source.graphql.js";
import grammar10 from "./vendor/starry-night/lang/source.ini.js";
import grammar11 from "./vendor/starry-night/lang/source.java.js";
import grammar12 from "./vendor/starry-night/lang/source.js.js";
import grammar13 from "./vendor/starry-night/lang/source.json.js";
import grammar14 from "./vendor/starry-night/lang/source.kotlin.js";
import grammar15 from "./vendor/starry-night/lang/source.lua.js";
import grammar16 from "./vendor/starry-night/lang/source.makefile.js";
import grammar17 from "./vendor/starry-night/lang/source.objc.js";
import grammar18 from "./vendor/starry-night/lang/source.objc.platform.js";
import grammar19 from "./vendor/starry-night/lang/source.perl.js";
import grammar20 from "./vendor/starry-night/lang/source.powershell.js";
import grammar21 from "./vendor/starry-night/lang/source.python.js";
import grammar22 from "./vendor/starry-night/lang/source.r.js";
import grammar23 from "./vendor/starry-night/lang/source.ruby.js";
import grammar24 from "./vendor/starry-night/lang/source.rust.js";
import grammar25 from "./vendor/starry-night/lang/source.shell.js";
import grammar26 from "./vendor/starry-night/lang/source.sql.js";
import grammar27 from "./vendor/starry-night/lang/source.swift.js";
import grammar28 from "./vendor/starry-night/lang/source.ts.js";
import grammar29 from "./vendor/starry-night/lang/source.vbnet.js";
import grammar30 from "./vendor/starry-night/lang/source.yaml.js";
import grammar31 from "./vendor/starry-night/lang/text.html.basic.js";
import grammar32 from "./vendor/starry-night/lang/text.html.php.js";
import grammar33 from "./vendor/starry-night/lang/text.md.js";
import grammar34 from "./vendor/starry-night/lang/text.xml.js";
import grammar35 from "./vendor/starry-night/lang/text.xml.svg.js";

const grammars = [
    grammar1,
    grammar2,
    grammar3,
    grammar4,
    grammar5,
    grammar6,
    grammar7,
    grammar8,
    grammar9,
    grammar10,
    grammar11,
    grammar12,
    grammar13,
    grammar14,
    grammar15,
    grammar16,
    grammar17,
    grammar18,
    grammar19,
    grammar20,
    grammar21,
    grammar22,
    grammar23,
    grammar24,
    grammar25,
    grammar26,
    grammar27,
    grammar28,
    grammar29,
    grammar30,
    grammar31,
    grammar32,
    grammar33,
    grammar34,
    grammar35,
];

export const starryNight = await createStarryNight(grammars, {
    getOnigurumaUrlFetch: () => new URL("/vendor/vscode-oniguruma/onig.wasm", document.baseURI),
});

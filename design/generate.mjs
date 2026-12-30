import {readFileSync, writeFileSync} from 'node:fs';
const path = name => new URL(name, import.meta.url);
const tokens = JSON.parse(readFileSync(path('tokens.json')));
let css = ':root {\n', dart = "import 'package:flutter/material.dart';\n\nabstract final class Khatoon {\n";
for (const [key,value] of Object.entries(tokens)) {
  const unit = key==='motion'?'ms':typeof value==='number' && key!=='opacity'?'px':'';
  css += '  --'+key+': '+value+unit+';\n';
  const expr = key==='font' ? "'"+value+"'" : typeof value==='string' ? 'Color(0xFF'+value.slice(1)+')' :
    key==='motion' ? 'Duration(milliseconds: '+value+')' : Number.isInteger(value)?value+'.0':value;
  dart += '  static const '+key+' = '+expr+';\n';
}
css += '  --shadow: 0 var(--offset) var(--blur) rgb(0 0 0 / var(--opacity));\n}\n';
writeFileSync(path('../Store/wwwroot/theme.css'),css+readFileSync(path('store.css'),'utf8').replaceAll('BREAKPOINT',tokens.mobile+'px'));
writeFileSync(path('../lib/design/theme.dart'),dart+`
  static final shadow = BoxShadow(
    color: dark.withValues(alpha: opacity),
    offset: const Offset(0, offset),
    blurRadius: blur,
  );
  static final theme = ThemeData(
    fontFamily: font,
    scaffoldBackgroundColor: background,
    colorScheme: ColorScheme.fromSeed(seedColor: primary).copyWith(
      primary: primary, onPrimary: white, primaryContainer: light, onSurface: dark,
    ),
    textTheme: const TextTheme(
      bodyMedium: TextStyle(fontSize: body),
      titleLarge: TextStyle(fontSize: title),
    ),
    inputDecorationTheme: InputDecorationTheme(
      border: OutlineInputBorder(borderRadius: BorderRadius.circular(radius)),
    ),
  );
}
`);

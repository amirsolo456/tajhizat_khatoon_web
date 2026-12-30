import 'package:flutter/material.dart';

abstract final class Khatoon {
  static const primary = Color(0xFF176B3A);
  static const dark = Color(0xFF10482B);
  static const light = Color(0xFFE8F4EC);
  static const white = Color(0xFFFFFFFF);
  static const background = Color(0xFFF5F7F6);
  static const font = 'Vazirmatn';
  static const body = 16.0;
  static const title = 24.0;
  static const small = 8.0;
  static const gap = 16.0;
  static const large = 32.0;
  static const radius = 16.0;
  static const blur = 16.0;
  static const offset = 4.0;
  static const opacity = 0.08;
  static const mobile = 760.0;
  static const motion = Duration(milliseconds: 180);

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

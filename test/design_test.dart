import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:tajhizat_khatoon_web/design/widgets.dart';
import 'package:tajhizat_khatoon_web/design/theme.dart';

void main() {
  testWidgets('Portal controls inherit Persian direction and brand theme', (tester) async {
    await tester.pumpWidget(const MaterialApp(
      home: KhatoonSurface(child: Scaffold(
        body: KhatoonButton(label: 'جستجو', onPressed: null),
      )),
    ));
    final context = tester.element(find.text('جستجو'));
    expect(Directionality.of(context), TextDirection.rtl);
    expect(Theme.of(context).colorScheme.primary, Khatoon.primary);
  });
}

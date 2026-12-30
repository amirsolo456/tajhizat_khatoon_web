import 'package:flutter/material.dart';
import 'theme.dart';

class KhatoonSurface extends StatelessWidget {
  const KhatoonSurface({super.key, required this.child});
  final Widget child;

  @override
  Widget build(BuildContext context) => Directionality(
    textDirection: TextDirection.rtl,
    child: Theme(data: Khatoon.theme, child: child),
  );
}

class KhatoonButton extends StatelessWidget {
  const KhatoonButton({super.key, required this.label, required this.onPressed});
  final String label;
  final VoidCallback? onPressed;

  @override
  Widget build(BuildContext context) => FilledButton(
    style: FilledButton.styleFrom(
      padding: const EdgeInsets.all(Khatoon.gap),
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(Khatoon.radius),
      ),
    ),
    onPressed: onPressed,
    child: Text(label),
  );
}

import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';

import 'janus_colors.dart';

/// Rayons et espaces communs.
abstract final class Shape {
  static const double control = 14;
  static const double panel = 20;
  static const double gap = 12;
  static const double page = 18;

  /// Hauteur d'une action principale : elle s'atteint du pouce, dans une rame qui bouge.
  static const double action = 56;
}

/// Vrai si la personne a nettement agrandi le texte : les éléments côte à côte passent alors l'un sous l'autre.
bool largeText(BuildContext context) => MediaQuery.textScalerOf(context).scale(16) > 21;

/// Thème de Janus, de jour ou de nuit. En arabe, une seule famille de police couvre les titres et le texte.
ThemeData janusTheme(Brightness brightness, {bool arabic = false}) {
  final colors = brightness == Brightness.light ? JanusColors.light : JanusColors.dark;
  const package = 'janus_ui';
  final text = arabic ? 'packages/$package/PlexArabic' : 'packages/$package/Hanken';
  final display = arabic ? text : 'packages/$package/Bricolage';
  final fallback = [arabic ? 'packages/$package/Hanken' : 'packages/$package/PlexArabic'];

  TextStyle body(double size, FontWeight weight, {Color? color, double height = 1.4}) => TextStyle(
    fontFamily: text,
    fontFamilyFallback: fallback,
    fontSize: size,
    fontWeight: weight,
    height: arabic ? height + 0.15 : height,
    letterSpacing: 0,
    color: color ?? colors.ink,
    fontFeatures: const [FontFeature.tabularFigures()],
  );
  TextStyle title(double size, FontWeight weight) => TextStyle(
    fontFamily: display,
    fontFamilyFallback: fallback,
    fontSize: size,
    fontWeight: arabic && weight == FontWeight.w800 ? FontWeight.w700 : weight,
    height: arabic ? 1.35 : 1.15,
    letterSpacing: arabic ? 0 : -0.015 * size,
    color: colors.ink,
  );

  final texts = TextTheme(
    displayLarge: title(44, FontWeight.w800),
    displayMedium: title(36, FontWeight.w800),
    displaySmall: title(30, FontWeight.w700),
    headlineLarge: title(28, FontWeight.w700),
    headlineMedium: title(24, FontWeight.w700),
    headlineSmall: title(20, FontWeight.w700),
    titleLarge: title(19, FontWeight.w700),
    titleMedium: body(16.5, FontWeight.w600),
    titleSmall: body(15, FontWeight.w600),
    bodyLarge: body(17, FontWeight.w400),
    bodyMedium: body(15.5, FontWeight.w400),
    bodySmall: body(14, FontWeight.w400, color: colors.inkSoft),
    labelLarge: body(16.5, FontWeight.w600, height: 1.2),
    labelMedium: body(13.5, FontWeight.w600, height: 1.2),
    labelSmall: body(12.5, FontWeight.w600, height: 1.2),
  );
  final scheme = ColorScheme(
    brightness: brightness,
    primary: colors.action,
    onPrimary: colors.onAction,
    secondary: colors.link,
    onSecondary: colors.surface,
    error: colors.bad,
    onError: colors.surface,
    surface: colors.surface,
    onSurface: colors.ink,
    onSurfaceVariant: colors.inkSoft,
    outline: colors.inkSoft,
    outlineVariant: colors.rule,
    surfaceContainerHighest: colors.fill,
    surfaceTint: Colors.transparent,
  );
  final rounded = RoundedRectangleBorder(borderRadius: BorderRadius.circular(Shape.action / 2));
  OutlineInputBorder field(Color color, double width) => OutlineInputBorder(
    borderRadius: BorderRadius.circular(Shape.control),
    borderSide: BorderSide(color: color, width: width),
  );

  return ThemeData(
    useMaterial3: true,
    brightness: brightness,
    colorScheme: scheme,
    scaffoldBackgroundColor: colors.ground,
    fontFamily: text,
    fontFamilyFallback: fallback,
    textTheme: texts,
    extensions: [colors],
    splashFactory: InkSparkle.splashFactory,
    materialTapTargetSize: MaterialTapTargetSize.padded,
    appBarTheme: AppBarTheme(
      backgroundColor: colors.bar,
      foregroundColor: colors.onBar,
      elevation: 0,
      scrolledUnderElevation: 0,
      centerTitle: false,
      titleTextStyle: title(21, FontWeight.w700).copyWith(color: colors.onBar),
      systemOverlayStyle: SystemUiOverlayStyle.light.copyWith(statusBarColor: Colors.transparent),
    ),
    filledButtonTheme: FilledButtonThemeData(
      style: FilledButton.styleFrom(
        minimumSize: const Size(64, Shape.action),
        padding: const EdgeInsets.symmetric(horizontal: 24, vertical: 12),
        shape: rounded,
        textStyle: texts.labelLarge,
        backgroundColor: colors.action,
        foregroundColor: colors.onAction,
        disabledBackgroundColor: colors.ink.withValues(alpha: 0.12),
        disabledForegroundColor: colors.inkSoft,
      ),
    ),
    outlinedButtonTheme: OutlinedButtonThemeData(
      style: OutlinedButton.styleFrom(
        minimumSize: const Size(64, 48),
        padding: const EdgeInsets.symmetric(horizontal: 20, vertical: 10),
        shape: rounded,
        side: BorderSide.none,
        backgroundColor: colors.ink.withValues(alpha: 0.08),
        foregroundColor: colors.ink,
        textStyle: texts.labelLarge,
      ),
    ),
    textButtonTheme: TextButtonThemeData(
      style: TextButton.styleFrom(
        minimumSize: const Size(48, 48),
        foregroundColor: colors.link,
        textStyle: texts.labelLarge,
      ),
    ),
    inputDecorationTheme: InputDecorationThemeData(
      filled: true,
      fillColor: colors.surface,
      contentPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 16),
      labelStyle: texts.bodyMedium!.copyWith(color: colors.inkSoft),
      floatingLabelStyle: texts.labelLarge!.copyWith(color: colors.inkSoft),
      helperStyle: texts.bodySmall!.copyWith(fontWeight: FontWeight.w500),
      counterStyle: texts.bodySmall!.copyWith(fontWeight: FontWeight.w500),
      errorStyle: texts.bodySmall!.copyWith(color: colors.bad),
      errorMaxLines: 4,
      border: field(colors.inkSoft, 1),
      enabledBorder: field(colors.inkSoft, 1),
      focusedBorder: field(colors.link, 2.5),
      errorBorder: field(colors.bad, 1.5),
      focusedErrorBorder: field(colors.bad, 2.5),
    ),
    navigationBarTheme: NavigationBarThemeData(
      height: 68,
      backgroundColor: colors.surface,
      indicatorColor: colors.fill,
      elevation: 0,
      labelTextStyle: WidgetStateProperty.resolveWith(
        (states) =>
            texts.labelSmall!.copyWith(color: states.contains(WidgetState.selected) ? colors.ink : colors.inkSoft),
      ),
      iconTheme: WidgetStateProperty.resolveWith(
        (states) => IconThemeData(size: 25, color: states.contains(WidgetState.selected) ? colors.ink : colors.inkSoft),
      ),
    ),
    bottomSheetTheme: BottomSheetThemeData(
      backgroundColor: colors.surface,
      showDragHandle: true,
      dragHandleColor: colors.rule,
      shape: const RoundedRectangleBorder(borderRadius: BorderRadius.vertical(top: Radius.circular(Shape.panel + 6))),
    ),
    snackBarTheme: SnackBarThemeData(
      behavior: SnackBarBehavior.floating,
      elevation: 0,
      backgroundColor: colors.action,
      contentTextStyle: texts.titleSmall!.copyWith(color: colors.onAction),
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(Shape.control)),
    ),
    dividerTheme: DividerThemeData(color: colors.rule, thickness: 1, space: 1),
    progressIndicatorTheme: ProgressIndicatorThemeData(color: colors.action),
    pageTransitionsTheme: const PageTransitionsTheme(
      builders: {TargetPlatform.android: PredictiveBackPageTransitionsBuilder()},
    ),
  );
}

import java.util.Properties

plugins {
    id("com.android.application")
    // L'extension de Flutter s'applique après celles d'Android et de Kotlin.
    id("dev.flutter.flutter-gradle-plugin")
}

// Clé de publication : hors du dépôt, posée par la personne ou la CI qui publie. Sans elle, l'application se construit avec la clé
// d'essai d'Android et le dit dans sa version : elle ne peut pas être prise pour une version publiée.
val signing = Properties().apply {
    rootProject.file("key.properties").takeIf { it.exists() }?.inputStream()?.use(::load)
}

android {
    namespace = "tn.janus.voyageur"
    // Les notifications locales et AndroidX se compilent avec Android 17 ; le comportement visé (targetSdk) reste celui de Flutter.
    compileSdk = 37
    ndkVersion = flutter.ndkVersion

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
        // Demandé par les notifications locales.
        isCoreLibraryDesugaringEnabled = true
    }

    defaultConfig {
        applicationId = "tn.janus.voyageur"
        // Android 8 : clés matérielles et chiffrement modernes sur tous les téléphones acceptés.
        minSdk = 26
        targetSdk = flutter.targetSdkVersion
        versionCode = flutter.versionCode
        versionName = flutter.versionName
    }

    signingConfigs {
        if (signing.isNotEmpty()) {
            create("release") {
                storeFile = file(signing.getProperty("storeFile"))
                storePassword = signing.getProperty("storePassword")
                keyAlias = signing.getProperty("keyAlias")
                keyPassword = signing.getProperty("keyPassword")
            }
        }
    }

    buildTypes {
        debug {
            applicationIdSuffix = ".debug"
        }
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"))
            if (signing.isEmpty()) {
                signingConfig = signingConfigs.getByName("debug")
                versionNameSuffix = "-essai"
            } else {
                signingConfig = signingConfigs.getByName("release")
            }
        }
    }

    lint {
        abortOnError = true
        checkReleaseBuilds = true
    }
}

kotlin {
    compilerOptions {
        jvmTarget = org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17
    }
}

flutter {
    source = "../.."
}

dependencies {
    coreLibraryDesugaring("com.android.tools:desugar_jdk_libs:2.1.5")
}

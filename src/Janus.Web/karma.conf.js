// Karma configuration file, see link for more information
// https://karma-runner.github.io/1.0/config/configuration-file.html

const puppeteer = require('puppeteer');

module.exports = async function (config) {
  if (!process.env.CHROME_BIN) {
    try {
      process.env.CHROME_BIN = await puppeteer.executablePath();
    } catch (e) {
      console.warn('Could not resolve puppeteer executablePath:', e);
    }
  }

  config.set({
    basePath: '',
    frameworks: ['jasmine'],
    plugins: [
      require('karma-jasmine'),
      require('karma-chrome-launcher'),
      require('karma-jasmine-html-reporter'),
      require('karma-coverage')
    ],
    client: {
      jasmine: {
        // configuration options for Jasmine
      },
      clearContext: false
    },
    jasmineHtmlReporter: {
      suppressAll: true
    },
    coverageReporter: {
      dir: require('path').join(__dirname, './coverage/janus.web'),
      subdir: '.',
      reporters: [
        { type: 'html' },
        { type: 'text-summary' },
        { type: 'lcovonly' }
      ]
    },
    reporters: ['progress', 'kjhtml'],
    browsers: ['ChromeHeadlessCustom'],
    customLaunchers: {
      ChromeHeadlessCustom: {
        base: 'ChromeHeadless',
        flags: [
          '--no-sandbox',
          // WebGL calculé par le processeur : les tests du moteur 3D n'ont pas besoin d'une carte graphique.
          '--use-angle=swiftshader',
          '--enable-unsafe-swiftshader',
          '--disable-dev-shm-usage',
          '--headless=new',
          // Un écran d'ordinateur : la ville s'affiche à côté des écrans de téléphone.
          '--window-size=1440,1000',
          // Sans animation : un test lit l'écran arrivé, pas en route.
          '--force-prefers-reduced-motion',
          '--disable-crash-reporter',
          '--disable-features=Crashpad',
          '--remote-debugging-port=9222'
        ]
      }
    },
    // Le processeur construit et dessine toute la ville dans quelques tests : sur une petite machine, le navigateur ne répond pas
    // à Karma pendant ce temps. Il n'est pas perdu, il travaille.
    pingTimeout: 120_000,
    browserDisconnectTimeout: 30_000,
    browserNoActivityTimeout: 180_000,
    restartOnFileChange: true,
    singleRun: true
  });
};

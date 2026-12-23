import { ApplicationConfig, provideZoneChangeDetection } from '@angular/core';
import { TitleStrategy, provideRouter, withComponentInputBinding, withInMemoryScrolling, withNavigationErrorHandler } from '@angular/router';
import { provideHttpClient, withInterceptors, withXhr } from '@angular/common/http';

import { routes } from './app.routes';
import { errorInterceptor } from './core/interceptors/error.interceptor';
import { sessionInterceptor } from './core/interceptors/session.interceptor';
import { JanusTitleStrategy } from './core/services/title.strategy';
import { reloadStalePage } from './core/utils/stale-page';

export const appConfig: ApplicationConfig = {
  providers: [
    provideZoneChangeDetection({ eventCoalescing: true }),
    provideRouter(routes, withComponentInputBinding(), withInMemoryScrolling({ scrollPositionRestoration: 'top' }), withNavigationErrorHandler(reloadStalePage)),
    { provide: TitleStrategy, useClass: JanusTitleStrategy },
    // Angular 22 : backend XHR conservé explicitement (fetch devient le défaut), comportement inchangé.
    provideHttpClient(withXhr(), withInterceptors([sessionInterceptor, errorInterceptor]))
  ]
};

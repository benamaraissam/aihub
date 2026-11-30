import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { ApplicationConfig, inject, provideAppInitializer, provideBrowserGlobalErrorListeners, provideZonelessChangeDetection } from '@angular/core';
import { provideRouter, TitleStrategy, withComponentInputBinding, withRouterConfig } from '@angular/router';
import { AbstractSecurityStorage, DefaultLocalStorageService, provideAuth, StsConfigLoader } from 'angular-auth-oidc-client';
import { routes } from './app.routes';
import { authInterceptor } from './core/auth/auth.interceptor';
import { AuthStore } from './core/auth/auth.store';
import { oidcConfigLoaderFactory } from './core/auth/oidc-config.loader';
import { BootService } from './core/services/boot.service';
import { AppTitleStrategy } from './core/services/title.strategy';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideZonelessChangeDetection(),
    provideRouter(
      routes,
      withComponentInputBinding(),
      withRouterConfig({ paramsInheritanceStrategy: 'always' }),
    ),
    { provide: TitleStrategy, useExisting: AppTitleStrategy },
    provideHttpClient(withInterceptors([authInterceptor])),
    provideAuth({
      loader: { provide: StsConfigLoader, useFactory: oidcConfigLoaderFactory, deps: [AuthStore] },
    }),
    // Keep the session across reloads and tabs (tokens are refreshed with refresh tokens).
    { provide: AbstractSecurityStorage, useClass: DefaultLocalStorageService },
    provideAppInitializer(() => inject(BootService).start()),
  ],
};

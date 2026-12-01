import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { ServerDetail } from '../../core/api/models';
import { AppConfigService } from '../../core/config/app-config.service';
import { NotifyService } from '../../core/services/notify.service';
import { ServerSettingsComponent } from './server-settings.component';

const API = 'http://127.0.0.1:5080';
const server = (access: string) =>
  ({
    slug: 'github',
    title: 'GitHub',
    summary: 'Issues and pull requests for the team.',
    readme: '# GitHub',
    tags: ['git'],
    category: null,
    homepage: null,
    repository_url: null,
    license: 'MIT',
    visibility: 'private',
    access,
    latest_version: { bundled_skills: ['pdf-processing'] },
  }) as unknown as ServerDetail;

describe('ServerSettingsComponent', () => {
  let fixture: ComponentFixture<ServerSettingsComponent>;
  let http: HttpTestingController;
  let el: HTMLElement;

  const settle = async () => {
    TestBed.tick();
    await new Promise((r) => setTimeout(r));
    TestBed.tick();
  };

  const create = async (access: string) => {
    TestBed.configureTestingModule({
      imports: [ServerSettingsComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: NotifyService, useValue: { success: jest.fn(), error: jest.fn() } }],
    });
    TestBed.inject(AppConfigService).set({ apiBaseUrl: API });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ServerSettingsComponent);
    fixture.componentRef.setInput('server', server(access));
    el = fixture.nativeElement as HTMLElement;
    await settle();
    http.expectOne(`${API}/api/categories`).flush([]);
    await settle();
  };

  afterEach(() => http.verify());

  it('saves the edited details', async () => {
    await create('manager');
    const title = el.querySelector<HTMLInputElement>('#ss-title')!;
    title.value = 'GitHub (team)';
    title.dispatchEvent(new Event('input'));
    await settle();
    el.querySelector<HTMLButtonElement>('[data-testid="save-server"]')!.click();

    const req = http.expectOne(`${API}/api/servers/github`);
    expect(req.request.method).toBe('PATCH');
    expect(req.request.body).toMatchObject({ title: 'GitHub (team)', tags: ['git'], license: 'MIT', category_slug: '' });
    req.flush(server('manager'));
    expect(el.querySelector('[data-testid="delete-server"]')).toBeNull(); // managers cannot delete
  });

  it('lets the owner delete the server after confirming', async () => {
    await create('owner');
    const navigate = jest.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const confirm = jest.spyOn(window, 'confirm').mockReturnValue(true);
    el.querySelector<HTMLButtonElement>('[data-testid="delete-server"]')!.click();

    const req = http.expectOne(`${API}/api/servers/github`);
    expect(req.request.method).toBe('DELETE');
    req.flush(null);
    expect(confirm).toHaveBeenCalled();
    expect(navigate).toHaveBeenCalledWith(['/servers']);
  });
});

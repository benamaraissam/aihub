import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AppConfigService } from '../../core/config/app-config.service';
import { NotifyService } from '../../core/services/notify.service';
import { BundledSkillsComponent } from './bundled-skills.component';

const API = 'http://127.0.0.1:5080';
const skill = (name: string) => ({ id: name, name, description: `${name} skill`, icon_url: null, license: null, tags: [], status: 'approved', visibility: 'public', is_featured: false, install_count: 0, updated_at: '2026-12-01T00:00:00Z', category: null, owner: { id: 'u1', username: 'alice', display_name: 'Alice' }, latest_version: null });

describe('BundledSkillsComponent', () => {
  let fixture: ComponentFixture<BundledSkillsComponent>;
  let http: HttpTestingController;
  let el: HTMLElement;

  const settle = async () => {
    TestBed.tick();
    await new Promise((r) => setTimeout(r));
    TestBed.tick();
  };

  const create = async (canEdit: boolean) => {
    TestBed.configureTestingModule({
      imports: [BundledSkillsComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: NotifyService, useValue: { success: jest.fn(), error: jest.fn() } }],
    });
    TestBed.inject(AppConfigService).set({ apiBaseUrl: API });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(BundledSkillsComponent);
    fixture.componentRef.setInput('slug', 'github');
    fixture.componentRef.setInput('names', ['pdf-processing']);
    fixture.componentRef.setInput('canEdit', canEdit);
    el = fixture.nativeElement as HTMLElement;
    await settle();
    http.expectOne(`${API}/api/servers/github/skills`).flush([skill('pdf-processing')]);
    await settle();
  };

  afterEach(() => http.verify());

  it('lets managers remove a bundled skill in place and save', async () => {
    await create(true);
    const saved: string[][] = [];
    fixture.componentInstance.saved.subscribe((n) => saved.push(n));

    el.querySelector<HTMLButtonElement>('[data-testid="edit-skills"]')!.click();
    await settle();
    expect(el.querySelectorAll('[data-testid="skill-chip"]').length).toBe(1);
    el.querySelector<HTMLButtonElement>('[aria-label="Remove pdf-processing"]')!.click();
    await settle();
    el.querySelector<HTMLButtonElement>('[data-testid="save-skills"]')!.click();

    const req = http.expectOne(`${API}/api/servers/github/skills`);
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual({ bundled_skills: [] });
    req.flush([]);
    await settle();
    expect(saved).toEqual([[]]);
    expect(el.querySelector('[data-testid="skills-editor"]')).toBeNull();
    expect(el.textContent).toContain('No published skills are bundled');
  });

  it('hides Edit from viewers', async () => {
    await create(false);
    expect(el.querySelector('[data-testid="edit-skills"]')).toBeNull();
  });
});

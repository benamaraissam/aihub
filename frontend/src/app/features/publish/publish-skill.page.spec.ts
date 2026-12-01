import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { API } from '../../../testing/fixtures';
import { SkillValidation } from '../../core/api/models';
import { AppConfigService } from '../../core/config/app-config.service';
import { PublishSkillPage, VALIDATION_DEBOUNCE_MS } from './publish-skill.page';

const VALID: SkillValidation = {
  name: 'my-skill',
  description: 'What this skill does.',
  license: 'MIT',
  allowed_tools: ['Read'],
  compatibility: null,
  frontmatter: {},
  files: [{ path: 'SKILL.md', size: 300 }],
  total_bytes: 300,
};

describe('PublishSkillPage', () => {
  let fixture: ComponentFixture<PublishSkillPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  /** Runs effects/change detection and lets async work (router, microtasks) finish. Not `whenStable()`: open HTTP requests keep the app unstable. */
  const settle = async () => {
    TestBed.tick();
    await new Promise((r) => setTimeout(r));
    TestBed.tick();
  };
  const debounce = async () => {
    await new Promise((r) => setTimeout(r, VALIDATION_DEBOUNCE_MS + 30));
    await settle();
  };
  const panel = () => el.querySelector('[data-testid="validation-panel"]')?.textContent ?? '';
  const publishButton = () => el.querySelector<HTMLButtonElement>('[data-testid="publish-skill"]');

  beforeEach(async () => {
    TestBed.configureTestingModule({ imports: [PublishSkillPage], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    TestBed.inject(AppConfigService).set({ apiBaseUrl: API });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(PublishSkillPage);
    el = fixture.nativeElement as HTMLElement;
    await settle();
    http.expectOne(`${API}/api/categories`).flush([]);
  });

  afterEach(() => http.verify());

  it('debounces validation and surfaces the server reason inline', async () => {
    http.expectNone(`${API}/api/skills/validate`);
    expect(panel()).toContain('Validating');

    const editor = el.querySelector<HTMLTextAreaElement>('[data-testid="skill-editor"]');
    if (!editor) throw new Error('editor missing');
    editor.value = '---\nname: my-skill\ndescription: Test skill.\nfoo: bar\n---\n# Body';
    editor.dispatchEvent(new Event('input'));
    await debounce();

    const req = http.expectOne(`${API}/api/skills/validate`);
    const body = req.request.body as { files: { path: string; content: string }[] };
    expect(body.files.find((f) => f.path === 'SKILL.md')?.content).toContain('foo: bar');
    req.flush(
      { title: 'One or more validation errors occurred.', status: 422, detail: 'Unknown frontmatter keys: foo', errors: { files: ['Unknown frontmatter keys: foo'] } },
      { status: 422, statusText: 'Unprocessable Entity' },
    );
    await settle();

    expect(panel()).toContain('Not a valid Agent Skill');
    expect(panel()).toContain('Unknown frontmatter keys: foo');
    expect(panel().match(/Unknown frontmatter keys: foo/g)).toHaveLength(1);
    expect(publishButton()?.disabled).toBe(true);
  });

  it('enables publishing once valid and shows a rejection from the API', async () => {
    await debounce();
    http.expectOne(`${API}/api/skills/validate`).flush(VALID);
    await settle();
    expect(panel()).toContain('Valid Agent Skill');
    expect(publishButton()?.disabled).toBe(false);

    publishButton()?.click();
    await settle();
    const req = http.expectOne(`${API}/api/skills`);
    expect(req.request.method).toBe('POST');
    req.flush({ title: 'Conflict', detail: 'Version 1.0.0 of my-skill already exists' }, { status: 409, statusText: 'Conflict' });
    await settle();
    expect(el.querySelector('[data-testid="publish-error"]')?.textContent).toContain('Version 1.0.0 of my-skill already exists');
  });

  it('navigates to the skill after a successful publish', async () => {
    const navigate = jest.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    await debounce();
    http.expectOne(`${API}/api/skills/validate`).flush(VALID);
    await settle();
    publishButton()?.click();
    await settle();
    http.expectOne(`${API}/api/skills`).flush({ name: 'my-skill', status: 'pending' });
    await settle();
    expect(navigate).toHaveBeenCalledWith(['/skills', 'my-skill']);
  });

  it('rejects hidden or parent paths', async () => {
    const input = el.querySelector<HTMLInputElement>('#new-file');
    if (!input) throw new Error('input missing');
    input.value = '../secrets.txt';
    input.dispatchEvent(new Event('input'));
    await settle();
    input.form?.dispatchEvent(new Event('submit'));
    await settle();
    expect(el.textContent).toContain('Use a relative file path inside the skill, without hidden or parent folders.');
    await debounce();
    http.expectOne(`${API}/api/skills/validate`).flush(VALID);
  });
});

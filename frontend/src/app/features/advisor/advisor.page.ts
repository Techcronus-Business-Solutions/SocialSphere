import { Component, computed, effect, inject, signal } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { Router, RouterLink } from '@angular/router';
import { AdvisorDays, AdvisorStateService } from '../../core/advisor-state.service';
import { AdvisorAction, AdvisorPriority, AdvisorRecommendation } from '../../core/models';
import { StudioStateService } from '../../core/studio-state.service';
import { formatInZone, shortDate } from '../../core/time';

const AREA: Record<AdvisorRecommendation['area'], { label: string; icon: string }> = {
  timing: { label: 'Timing', icon: 'schedule' },
  content: { label: 'Content', icon: 'edit_note' },
  platform: { label: 'Platform', icon: 'devices' },
  consistency: { label: 'Consistency', icon: 'event_repeat' },
  engagement: { label: 'Engagement', icon: 'favorite' },
  planning: { label: 'Planning', icon: 'event_note' },
};

const PRIORITY: Record<AdvisorPriority, { label: string; tone: string }> = {
  high: { label: 'High priority', tone: 'bad' },
  medium: { label: 'Medium priority', tone: 'warn' },
  low: { label: 'Low priority', tone: 'plain' },
};

/**
 * Growth Advisor: a few practical suggestions, each tied to numbers from the analytics. The advice is written by
 * OpenAI when it is set up and by the app's own rules otherwise, and the page always says which. The figures are
 * always calculated by the app.
 */
@Component({
  selector: 'app-advisor-page',
  imports: [RouterLink, MatIconModule, MatProgressSpinnerModule],
  templateUrl: './advisor.page.html',
  styleUrl: './advisor.page.scss',
})
export class AdvisorPage {
  protected readonly state = inject(AdvisorStateService);
  private readonly studio = inject(StudioStateService);
  private readonly router = inject(Router);

  protected readonly dayOptions: AdvisorDays[] = [14, 30];
  /** True when the advice is taking a while, so the wait is explained. */
  protected readonly slow = signal(false);

  protected readonly view = computed(() => {
    const r = this.state.result();
    if (!r) return null;
    const facts = new Map(r.facts.map((f) => [f.id, f]));
    return {
      r,
      range: r.from && r.to ? `${shortDate(r.from)} – ${shortDate(r.to)}` : null,
      generated: formatInZone(r.generatedAtUtc, r.timeZone),
      usesAi: r.source === 'OpenAI',
      recs: r.recommendations.map((rec) => ({
        rec,
        area: AREA[rec.area] ?? AREA.planning,
        priority: PRIORITY[rec.priority] ?? PRIORITY.low,
        evidence: rec.evidence.map((id) => facts.get(id)).filter((f) => !!f),
      })),
    };
  });

  constructor() {
    this.state.ensure();
    effect((onCleanup) => {
      if (!this.state.loading()) {
        this.slow.set(false);
        return;
      }
      const timer = setTimeout(() => this.slow.set(true), 4000);
      onCleanup(() => clearTimeout(timer));
    });
  }

  protected act(action: AdvisorAction): void {
    switch (action.type) {
      case 'studio':
        if (!action.topic) return;
        this.studio.prefillFromAdvice({ platform: action.platform, topic: action.topic, objective: action.objective });
        void this.router.navigate(['/studio']);
        break;
      case 'calendar':
        void this.router.navigate(['/calendar'], { queryParams: action.date ? { date: action.date } : {} });
        break;
      case 'composer':
        if (action.postId) void this.router.navigate(['/composer', action.postId]);
        break;
    }
  }

  protected actionIcon(action: AdvisorAction): string {
    return action.type === 'studio' ? 'auto_awesome' : action.type === 'calendar' ? 'calendar_month' : 'edit';
  }
}

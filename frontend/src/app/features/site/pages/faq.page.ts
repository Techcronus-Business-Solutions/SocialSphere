import { Component, computed, signal } from '@angular/core';
import { CtaBandComponent } from '../parts/cta-band.component';
import { FaqListComponent } from '../parts/faq-list.component';
import { FAQ, FAQ_GROUPS } from '../site.data';
import { RevealDirective, RippleDirective } from '../site.directives';

/** All the questions, with a search box and a filter for each topic. */
@Component({
  selector: 'app-faq-page',
  imports: [FaqListComponent, CtaBandComponent, RevealDirective, RippleDirective],
  templateUrl: './faq.page.html',
  styleUrl: './faq.page.scss',
})
export class FaqPage {
  protected readonly groups = FAQ_GROUPS;
  protected readonly query = signal('');
  protected readonly group = signal<string>('All');
  protected readonly shown = computed(() => {
    const q = this.query().trim().toLowerCase();
    const g = this.group();
    return FAQ.filter((x) => (g === 'All' || x.group === g) && (!q || `${x.q} ${x.a}`.toLowerCase().includes(q)));
  });

  protected onSearch(e: Event): void {
    this.query.set((e.target as HTMLInputElement).value);
  }

  protected clear(): void {
    this.query.set('');
    this.group.set('All');
  }
}

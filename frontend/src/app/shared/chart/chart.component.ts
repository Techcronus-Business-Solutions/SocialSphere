import { Component, DestroyRef, ElementRef, effect, inject, input, untracked, viewChild } from '@angular/core';
import {
  BarController, BarElement, CategoryScale, Chart, ChartConfiguration, Filler, LinearScale, LineController, LineElement, PointElement, Tooltip,
} from 'chart.js';

/** The two kinds of chart the app draws. */
export type AppChartConfig = ChartConfiguration<'line'> | ChartConfiguration<'bar'>;

// Only what the app draws is registered, so the rest of Chart.js stays out of the bundle.
Chart.register(BarController, BarElement, LineController, LineElement, PointElement, CategoryScale, LinearScale, Filler, Tooltip);

/**
 * A thin Angular wrapper around one Chart.js chart. Give it a configuration; it draws it, redraws when the
 * configuration changes and cleans up when the page goes away. The text alternative goes in `label`.
 */
@Component({
  selector: 'app-chart',
  template: `
    <div class="wrap" [style.height.px]="height()">
      <canvas #canvas role="img" [attr.aria-label]="label()">{{ label() }}</canvas>
    </div>
  `,
  styles: `
    :host { display: block; }
    .wrap { position: relative; width: 100%; }
  `,
})
export class ChartComponent {
  readonly config = input.required<AppChartConfig>();
  readonly label = input('');
  readonly height = input(300);

  private readonly canvas = viewChild.required<ElementRef<HTMLCanvasElement>>('canvas');
  private chart: Chart | null = null;
  private type: string | null = null;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.chart?.destroy());
    effect(() => {
      const config = this.config();
      const el = this.canvas().nativeElement;
      untracked(() => this.draw(el, config));
    });
  }

  private draw(el: HTMLCanvasElement, config: AppChartConfig): void {
    if (this.chart && this.type === config.type) {
      // Same kind of chart: swap the numbers and options and let Chart.js animate the change.
      this.chart.data = config.data as Chart['data'];
      this.chart.options = (config.options ?? {}) as Chart['options'];
      this.chart.update();
      return;
    }
    this.chart?.destroy();
    this.type = config.type;
    this.chart = new Chart(el, config as ChartConfiguration);
  }
}

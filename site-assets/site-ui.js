// ProLoot: общий слой улучшений интерфейса. Работает поверх готовых страниц
// (React и серверных), ничего не удаляет из разметки — только добавляет и скрывает стилями.
(() => {
  const TG = 'https://t.me/Proloot36';
  const VK = 'https://vk.ru/proloot';
  const PHONE = '+79204133335';
  const PHONE_TEXT = '+7 920 413 33 35';
  const VK_MSG = 'https://vk.me/proloot';
  const MAP = 'https://yandex.ru/maps/org/pro_loot/65087614745/?ll=39.212513%2C51.673517&z=17';
  const MAP_REVIEWS = 'https://yandex.ru/maps/org/pro_loot/65087614745/reviews/';
  const MAP_WIDGET = 'https://yandex.ru/map-widget/v1/?oid=65087614745&ll=39.212513%2C51.673517&z=17';
  const PHOTOS = [
    ['/img/store-hall.webp', 'Торговый зал ProLoot'],
    ['/img/store-entrance.webp', 'Вход в магазин'],
    ['/img/store-counter.webp', 'Витрины и стойка'],
    ['/img/store-showcase.webp', 'Витрина с корпусами и 3D-принтерами'],
  ];
  const HOURS = 'Ежедневно 11:00–20:00';
  const ADDRESS = 'Воронеж, ул. 20-летия ВЛКСМ, 54А — ТЦ «Петровский Пассаж», −1 этаж';

  const meta = name => document.querySelector(`meta[name="${name}"]`)?.content ?? null;
  const roles = (meta('proloot-roles') || '').split(',').filter(Boolean);
  const staff = roles.some(r => r === 'admin' || r === 'editor');
  const showBestPrices = meta('proloot-best-prices') !== '0' || staff;

  const svg = (body, fill = false) =>
    `<svg viewBox="0 0 24 24" ${fill ? 'fill="currentColor"' : 'fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"'} aria-hidden="true">${body}</svg>`;
  const I = {
    search: svg('<circle cx="11" cy="11" r="8"/><path d="m21 21-4.3-4.3"/>'),
    tg: svg('<path d="M21.2 4.4 2.9 11.5c-1.2.5-1.2 1.2-.2 1.5l4.7 1.5 1.8 5.5c.2.6.3.9.8.9.4 0 .6-.2.9-.5l2.3-2.2 4.7 3.5c.9.5 1.5.2 1.7-.8l3.1-14.5c.3-1.3-.5-1.9-1.5-1.5Zm-11.6 10-.4 4.2-1.3-4.4 10.3-6.6-8.6 6.8Z"/>', true),
    vk: svg('<path d="M12.9 17.6C7 17.6 3.6 13.5 3.5 6.7h3c.1 5 2.3 7.1 4 7.5V6.7h2.8v4.3c1.7-.2 3.5-2.2 4.1-4.3h2.8c-.5 2.6-2.4 4.6-3.8 5.4 1.4.7 3.6 2.4 4.4 5.5h-3.1c-.7-2.1-2.3-3.7-4.4-3.9v3.9h-.4Z"/>', true),
    phone: svg('<path d="M22 16.9v3a2 2 0 0 1-2.2 2 19.8 19.8 0 0 1-8.6-3.1 19.5 19.5 0 0 1-6-6A19.8 19.8 0 0 1 2.1 4.2 2 2 0 0 1 4.1 2h3a2 2 0 0 1 2 1.7c.1.9.4 1.9.7 2.8a2 2 0 0 1-.5 2.1L8 9.9a16 16 0 0 0 6 6l1.3-1.3a2 2 0 0 1 2.1-.4c.9.3 1.9.6 2.8.7a2 2 0 0 1 1.7 2Z"/>'),
    pin: svg('<path d="M20 10c0 5-5.5 10.2-7.4 11.8a1 1 0 0 1-1.2 0C9.5 20.2 4 15 4 10a8 8 0 0 1 16 0"/><circle cx="12" cy="10" r="3"/>'),
    chat: svg('<path d="M7.9 20A9 9 0 1 0 4 16.1L2 22Z"/>'),
    arrow: svg('<path d="M5 12h14"/><path d="m12 5 7 7-7 7"/>'),
    pc: svg('<rect x="4" y="2" width="9" height="20" rx="2"/><path d="M8 6h1M8 10h1"/><path d="M17 8h3v12h-3"/><circle cx="8.5" cy="16" r="1.5"/>'),
    pad: svg('<path d="M6 11h4M8 9v4M15 12h.01M18 10h.01"/><path d="M17.3 5H6.7a4 4 0 0 0-4 3.6L2 15.2A3 3 0 0 0 5 18.5c1 0 1.9-.5 2.4-1.3L8.7 15h6.6l1.3 2.2c.5.8 1.4 1.3 2.4 1.3a3 3 0 0 0 3-3.3l-.7-6.6A4 4 0 0 0 17.3 5Z"/>'),
    swap: svg('<path d="m16 3 4 4-4 4"/><path d="M20 7H4"/><path d="m8 21-4-4 4-4"/><path d="M4 17h16"/>'),
    pulse: svg('<path d="M22 12h-4l-3 9L9 3l-3 9H2"/>'),
    clock: svg('<circle cx="12" cy="12" r="10"/><path d="M12 6v6l4 2"/>'),
    star: svg('<path d="M12 2l3.1 6.3 6.9 1-5 4.9 1.2 6.8L12 17.8 5.8 21l1.2-6.8-5-4.9 6.9-1z"/>', true),
  };

  const el = html => { const t = document.createElement('template'); t.innerHTML = html.trim(); return t.content.firstElementChild; };
  const path = () => location.pathname.replace(/\/+$/, '') || '/';
  const ext = 'target="_blank" rel="noopener"';
  document.documentElement.classList.add('sx-js');

  // ---------- Шапка ----------
  function header() {
    document.querySelectorAll('header.header').forEach(hd => {
      hd.querySelectorAll('nav a[href="/best-prices"]').forEach(a => { a.hidden = !showBestPrices; });
      hd.querySelectorAll('nav a[href="/important"]').forEach(a => {
        const t = [...a.childNodes].find(n => n.nodeType === 3);
        if (t && t.nodeValue !== 'Полезное') t.nodeValue = 'Полезное';
      });
      if (!hd.querySelector('.sx-search-toggle') && document.querySelector('.site-search-bar')) {
        const btn = el(`<button type="button" class="sx-search-toggle" aria-label="Поиск по сайту" aria-expanded="false" title="Поиск">${I.search}</button>`);
        btn.addEventListener('click', () => {
          const open = document.body.classList.toggle('sx-search-open');
          btn.setAttribute('aria-expanded', String(open));
          if (open) document.querySelector('.site-search-bar input')?.focus();
        });
        const acc = hd.querySelector('.header-admin');
        if (acc) hd.insertBefore(btn, acc); else hd.append(btn);
      }
    });
    const searching = path() === '/search' || new URLSearchParams(location.search).has('q');
    if (searching) document.body.classList.add('sx-search-open');
    document.querySelectorAll('.contact-strip').forEach(cs => {
      if (cs.querySelector('.sx-strip')) return;
      cs.insertBefore(el(`<span class="sx-strip"><span class="sx-hours">${I.clock}${HOURS}</span><a href="${MAP}" ${ext}>${I.pin}Как добраться</a><a href="${VK}" ${ext}>${I.vk}ВКонтакте</a></span>`), cs.lastElementChild);
    });
  }

  // ---------- Подвал ----------
  function footer() {
    document.querySelectorAll('footer.site-footer').forEach(f => {
      if (f.querySelector('.sx-footer')) return;
      f.append(el(`<div class="sx-footer">
        <div>
          <a class="sx-fbrand" href="/">PRO<span>LOOT</span></a>
          <p class="sx-fslogan">Меньше поисков. Больше игры.<br>Игровая техника в Воронеже.</p>
          <div class="sx-socials"><a href="${VK}" ${ext} aria-label="ВКонтакте">${I.vk}</a><a href="tel:${PHONE}" aria-label="Позвонить">${I.phone}</a></div>
        </div>
        <nav aria-label="Разделы сайта"><h4>Разделы</h4><ul>
          <li><a href="/products">Наши товары</a></li>
          ${showBestPrices ? '<li><a href="/best-prices">Лучшие цены</a></li>' : ''}
          <li><a href="/news">Новости</a></li>
          <li><a href="/games">Наши игры</a></li>
          <li><a href="/important/system-rating">Рейтинг систем</a></li>
          <li><a href="/about">О нас</a></li>
        </ul></nav>
        <div><h4>Контакты</h4><ul>
          <li>${I.phone}<a href="tel:${PHONE}">${PHONE_TEXT}</a></li>
          <li>${I.vk}<a href="${VK}" ${ext}>ВКонтакте: vk.ru/proloot</a></li>
          <li>${I.tg}<a href="${TG}" ${ext}>Telegram: @Proloot36</a></li>
          <li>${I.pin}<a href="${MAP}" ${ext}>${ADDRESS}</a></li>
          <li>${I.clock}<span>${HOURS}</span></li>
        </ul></div>
        <div class="sx-promo"><strong>Проверьте свой компьютер</strong><p>Бесплатная программа ProLoot Tester: датчики, накопители, экран, звук и производительность.</p><a class="sx-btn" href="/important/system-tester">Скачать программу ${I.arrow}</a></div>
        <div class="sx-fbottom"><span>© ProLoot · ${new Date().getFullYear()}</span><span>ИП Обухов Я. И. · ИНН 366108568903</span></div>
      </div>`));
      f.classList.add('sx-ready');
    });
  }

  // ---------- Кнопка «Написать» ----------
  function fab() {
    if (document.querySelector('.sx-fab') || /^\/(admin|account|login|register)/.test(path())) return;
    const box = el(`<div class="sx-fab">
      <button type="button" aria-expanded="false" aria-haspopup="true">${I.chat}<span>Написать</span></button>
      <div class="sx-fab-menu" role="menu">
        <a role="menuitem" href="${VK_MSG}" ${ext}>${I.vk}Написать во ВКонтакте</a>
        <a role="menuitem" href="tel:${PHONE}">${I.phone}${PHONE_TEXT}</a>
        <a role="menuitem" href="${MAP}" ${ext}>${I.pin}Как добраться</a>
      </div></div>`);
    const btn = box.querySelector('button');
    btn.addEventListener('click', () => { const o = box.classList.toggle('open'); btn.setAttribute('aria-expanded', String(o)); });
    document.addEventListener('click', e => { if (!box.contains(e.target)) { box.classList.remove('open'); btn.setAttribute('aria-expanded', 'false'); } });
    document.addEventListener('keydown', e => { if (e.key === 'Escape') { box.classList.remove('open'); btn.setAttribute('aria-expanded', 'false'); } });
    document.body.append(box);
  }

  // ---------- Фото магазина ----------
  function storeGallery(where) {
    const items = PHOTOS.map(([src, alt], i) =>
      `<a class="sx-photo${i === 0 ? ' wide' : ''}" href="${src}" ${ext}><img src="${src}" alt="${alt}" loading="lazy"><span>${alt}</span></a>`).join('');
    const head = where === 'home'
      ? `<div class="sx-store-head"><div><p class="sx-eyebrow">Ждём в гости</p><h2>Наш магазин<span>.</span></h2><p>Видеокарты, консоли, игры, аксессуары и готовые сборки — всё можно посмотреть и потрогать. ТЦ «Петровский Пассаж», −1 этаж.</p></div><a class="sx-btn" href="${MAP}" ${ext}>${I.pin}Построить маршрут</a></div>`
      : '';
    return el(`<section class="sx-store sx-store-${where}">${head}<div class="sx-photos">${items}</div></section>`);
  }

  // ---------- Главная ----------
  function home() {
    if (path() !== '/') return;
    const main = document.querySelector('main.home-main');
    if (!main) return;
    if (!main.querySelector('.sx-hero')) {
      const hero = el(`<section class="sx-hero" aria-labelledby="sx-hero-title">
        <div>
          <p class="sx-eyebrow">Игровой магазин · Воронеж</p>
          <h1 id="sx-hero-title">Консоли, ноутбуки и&nbsp;игровые&nbsp;ПК<span>.</span></h1>
          <p class="sx-lead">Продаём, обмениваем и собираем технику для игр. Приходите посмотреть вживую в «Петровский Пассаж» или напишите — подскажем по наличию, ценам и конфигурации.</p>
          <div class="sx-actions">
            <a class="sx-btn primary" href="/products">Смотреть товары ${I.arrow}</a>
            <a class="sx-btn" href="${VK}" ${ext}>${I.vk}Мы ВКонтакте</a>
            <a class="sx-phone" href="tel:${PHONE}">${PHONE_TEXT}</a>
          </div>
          <div class="sx-ratings">
            <a class="sx-rating" href="${MAP_REVIEWS}" ${ext}><b>★</b><strong>4,9</strong>Яндекс Карты · 31 оценка</a>
            <a class="sx-rating" href="/about#reviews"><b>★</b><strong>5,0</strong>Авито · 41 отзыв</a>
            <a class="sx-rating" href="/about#reviews"><b>★</b><strong>5,0</strong>2ГИС · 5 оценок</a>
          </div>
        </div>
        <figure class="sx-hero-media"><img src="/img/building.webp" alt="ТЦ «Петровский Пассаж», где находится магазин ProLoot" width="840" height="560"><a class="sx-place" href="${MAP}" ${ext}>${I.pin}<span><strong>ТЦ «Петровский Пассаж», −1 этаж</strong>ул. 20-летия ВЛКСМ, 54А · ежедневно 11–20</span><em>Маршрут ${I.arrow}</em></a></figure>
      </section>`);
      const features = el(`<div class="sx-features">
        <a class="sx-feature" href="#sx-works"><span class="sx-ico">${I.pc}</span><h3>Игровые ПК под заказ</h3><p>Подберём комплектующие под ваши игры и бюджет и соберём компьютер.</p><span class="sx-more">Наши сборки →</span></a>
        <a class="sx-feature" href="/products"><span class="sx-ico">${I.pad}</span><h3>Консоли и ноутбуки</h3><p>PlayStation, Nintendo Switch, игровые ноутбуки и комплектующие.</p><span class="sx-more">В каталог →</span></a>
        <a class="sx-feature" href="${VK_MSG}" ${ext}><span class="sx-ico">${I.swap}</span><h3>Обмен техники</h3><p>Приносите свою консоль или ноутбук — обсудим обмен на новую технику.</p><span class="sx-more">Обсудить →</span></a>
        <a class="sx-feature" href="/important/system-tester"><span class="sx-ico">${I.pulse}</span><h3>Проверка компьютера</h3><p>Бесплатная программа ProLoot Tester: датчики, диски, экран и производительность.</p><span class="sx-more">Скачать →</span></a>
      </div>`);
      const store = storeGallery('home');
      main.prepend(hero, features, store);
      main.classList.add('sx-has-hero');
    }
    const works = main.querySelector('.works-section');
    if (works) {
      works.id ||= 'sx-works';
      const collage = works.querySelector('.works-collage');
      const cta = works.querySelector('.sx-cta');
      // React может пересоздать коллаж после загрузки фото — держим призыв сразу после него
      if (collage && cta && collage.nextElementSibling !== cta) collage.after(cta);
      if (collage && !cta) {
        collage.after(el(`<div class="sx-cta"><p><strong>Хотите такой же компьютер?</strong>Расскажите, во что играете и на какой бюджет рассчитываете — предложим конфигурацию.</p><div class="sx-actions"><a class="sx-btn primary" href="${VK_MSG}" ${ext}>${I.vk}Написать во ВКонтакте</a><a class="sx-btn" href="tel:${PHONE}">${I.phone}Позвонить</a></div></div>`));
      }
    }
    const newsHead = main.querySelector('.news-section .section-heading');
    if (newsHead && !newsHead.querySelector('.sx-section-link')) newsHead.append(el('<a class="sx-section-link" href="/news">Все новости →</a>'));
  }

  // ---------- О нас ----------
  function about() {
    if (path() !== '/about') return;
    // Актуальные оценки (обновлено 4 декабря 2026)
    const setText = (sel, text) => { const n = document.querySelector(sel); const t = n && [...n.childNodes].find(x => x.nodeType === 3); if (t && t.nodeValue !== text) t.nodeValue = text; };
    setText('.review-card.yandex > p', '31 оценка');
    setText('.review-card.avito > p', '41 отзыв');
    const date = document.querySelector('.reviews-date');
    const dt = date && [...date.childNodes].find(x => x.nodeType === 3);
    if (dt && dt.nodeValue.includes('24 сентября')) dt.nodeValue = dt.nodeValue.replace('24 сентября', '4 декабря');
    const reviews = document.querySelector('.reviews-section');
    if (reviews && !reviews.id) reviews.id = 'reviews';
    const panel = document.querySelector('.address-panel');
    if (!panel || panel.querySelector('.sx-visit')) return;
    panel.append(storeGallery('about'));
    panel.append(el(`<div class="sx-visit">
      <div class="sx-visit-info">
        <p><strong>${HOURS}.</strong> Мы на цокольном (−1) этаже торгового центра «Петровский Пассаж». Перед визитом можно уточнить наличие нужного товара — так вы точно не разминётесь с ним.</p>
        <div class="sx-actions">
          <a class="sx-btn primary" href="${MAP}" ${ext}>${I.pin}Построить маршрут</a>
          <a class="sx-btn" href="${VK_MSG}" ${ext}>${I.vk}Написать во ВКонтакте</a>
        </div>
      </div>
      <iframe class="sx-map" src="${MAP_WIDGET}" title="ProLoot на Яндекс Картах" loading="lazy" referrerpolicy="no-referrer-when-downgrade" allowfullscreen></iframe>
    </div>`));
  }

  // ---------- Телефоны ----------
  function mobile() {
    // Таблицы: подписи столбцов для вида «карточками»
    document.querySelectorAll('table.testing-table, table.bench-table').forEach(t => {
      const heads = [...t.querySelectorAll('thead th')].map(th => th.textContent.trim());
      if (!heads.length) return;
      t.classList.add('sx-cards');
      t.querySelectorAll('tbody tr').forEach(tr => [...tr.children].forEach((td, i) => {
        if (heads[i] !== undefined && td.dataset.label === undefined) td.dataset.label = heads[i];
      }));
    });
    document.querySelectorAll('.bench-diff').forEach(d => d.classList.toggle('sx-nodiff', d.textContent.trim() === '—'));

    // Фильтры: на телефоне видны поиск и кнопка, остальное — по кнопке «Фильтры»
    document.querySelectorAll('.catalog-filters, .testing-filters').forEach(f => {
      if (f.dataset.sxCollapse) return;
      const items = [...f.children].filter(c => c.tagName === 'LABEL' || c.classList.contains('choice-label'));
      const extra = items.filter(c => !c.querySelector('input[type=search]') && !c.classList.contains('catalog-search'));
      if (extra.length < 2 || !f.parentElement) return;
      f.dataset.sxCollapse = '1';
      extra.forEach(c => c.classList.add('sx-extra'));
      const active = extra.some(c => { const sel = c.querySelector('select'); return sel && sel.selectedIndex > 0; });
      const label = () => 'Фильтры и сортировка' + (active ? ' · выбраны' : '');
      const btn = el(`<button type="button" class="sx-filter-toggle" aria-expanded="false">${I.search}<span></span></button>`);
      btn.querySelector('svg').style.cssText = 'width:17px;height:17px';
      btn.querySelector('span').textContent = label();
      btn.addEventListener('click', () => {
        const open = f.classList.toggle('sx-open');
        btn.setAttribute('aria-expanded', String(open));
        btn.querySelector('span').textContent = open ? 'Скрыть фильтры' : label();
      });
      f.parentElement.insertBefore(btn, f);
    });

    // Пустой блок новостей на главной не показываем
    const news = document.querySelector('.home-main .news-section');
    if (news) news.classList.toggle('sx-empty', !news.querySelector('.post-card'));

    // Активный пункт меню — в видимой части прокручиваемой строки
    const nav = document.querySelector('header.header nav');
    const act = nav?.querySelector('a.active, a[aria-current]');
    if (nav && act && nav.scrollWidth > nav.clientWidth && nav.dataset.sxScrolled !== location.pathname) {
      nav.dataset.sxScrolled = location.pathname;
      nav.scrollLeft = act.offsetLeft - nav.clientWidth / 2 + act.offsetWidth / 2;
    }

    buyBar();
    swipeGallery();
  }

  // Цена и кнопка всегда под рукой, когда блок покупки ушёл за экран
  function buyBar() {
    const panel = document.querySelector('.buy-panel');
    if (!panel || document.querySelector('.sx-buybar')) return;
    const price = panel.querySelector('.product-price')?.textContent.trim();
    const action = panel.querySelector('a.primary-action');
    if (!price || !action) return;
    const bar = el(`<div class="sx-buybar" aria-hidden="true"><strong></strong><a></a></div>`);
    bar.querySelector('strong').textContent = price;
    const a = bar.querySelector('a');
    a.href = action.getAttribute('href');
    a.textContent = action.textContent.replace('↗', '').trim();
    document.body.append(bar);
    new IntersectionObserver(([e]) => {
      const show = !e.isIntersecting && e.boundingClientRect.top < 0;
      bar.classList.toggle('show', show);
      bar.setAttribute('aria-hidden', String(!show));
      document.body.classList.toggle('sx-has-bar', show);
    }).observe(panel);
  }

  // Листание фото товара пальцем
  function swipeGallery() {
    const stage = document.querySelector('.gallery-stage');
    if (!stage || stage.dataset.sxSwipe) return;
    stage.dataset.sxSwipe = '1';
    let x0 = null, y0 = null;
    stage.addEventListener('touchstart', e => { x0 = e.touches[0].clientX; y0 = e.touches[0].clientY; }, { passive: true });
    stage.addEventListener('touchend', e => {
      if (x0 === null) return;
      const dx = e.changedTouches[0].clientX - x0, dy = e.changedTouches[0].clientY - y0;
      x0 = null;
      if (Math.abs(dx) < 40 || Math.abs(dx) < Math.abs(dy)) return;
      const thumbs = [...document.querySelectorAll('[data-gallery-src]')];
      if (thumbs.length < 2) return;
      const cur = thumbs.findIndex(b => b.getAttribute('aria-pressed') === 'true');
      const next = (cur + (dx < 0 ? 1 : -1) + thumbs.length) % thumbs.length;
      thumbs[next].click();
    }, { passive: true });
  }

  // ---------- Редактор описаний (админка): жирный, отступ, спецзнаки ----------
  // Жирный текст хранится как **слова**: так его понимают и сайт, и страница товара.
  const SYMBOLS = [
    ['—', 'Длинное тире'], ['–', 'Короткое тире: 10–20'], ['·', 'Точка по центру'], ['«»', 'Кавычки-ёлочки'],
    ['…', 'Многоточие'], ['№', 'Номер'], ['₽', 'Рубль'], ['°', 'Градус'], ['×', 'Умножение: 1920×1080'],
  ];
  const INDENT = '     ';
  const mk = (tag, cls, text) => { const n = document.createElement(tag); n.className = cls; if (text) n.textContent = text; return n; };

  function setText(ta, value, s, e) {
    Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set.call(ta, value);
    ta.dispatchEvent(new Event('input', { bubbles: true }));
    const place = () => { ta.focus(); ta.setSelectionRange(s, e); };
    place();
    setTimeout(place, 0); // React перерисовывает поле после input
  }

  function insertText(ta, text) {
    const s = ta.selectionStart, e = ta.selectionEnd, v = ta.value;
    if (text === '«»') {
      const inner = v.slice(s, e);
      return setText(ta, v.slice(0, s) + '«' + inner + '»' + v.slice(e), s + 1, s + 1 + inner.length);
    }
    setText(ta, v.slice(0, s) + text + v.slice(e), s + text.length, s + text.length);
  }

  function toggleBold(ta) {
    const v = ta.value;
    let s = ta.selectionStart, e = ta.selectionEnd;
    while (s < e && /\s/.test(v[s])) s++;
    while (e > s && /\s/.test(v[e - 1])) e--;
    if (s === e) return setText(ta, v.slice(0, s) + '****' + v.slice(s), s + 2, s + 2);
    // Уже жирное — снять выделение
    if (v.slice(s - 2, s) === '**' && v.slice(e, e + 2) === '**')
      return setText(ta, v.slice(0, s - 2) + v.slice(s, e) + v.slice(e + 2), s - 2, e - 2);
    const sel = v.slice(s, e);
    if (/^\*\*[^]*\*\*$/.test(sel) && sel.length > 4)
      return setText(ta, v.slice(0, s) + sel.slice(2, -2) + v.slice(e), s, e - 4);
    // Несколько строк — каждую отдельно, чтобы разметка не рвалась переносом
    const out = sel.split('\n').map(l => l.trim() ? '**' + l.replace(/\*\*/g, '') + '**' : l).join('\n');
    setText(ta, v.slice(0, s) + out + v.slice(e), s, s + out.length);
  }

  function outdent(ta) {
    const v = ta.value, s = ta.selectionStart;
    const lineStart = v.lastIndexOf('\n', s - 1) + 1;
    const m = /^ {1,5}|^\t/.exec(v.slice(lineStart));
    if (!m) return;
    const n = m[0].length;
    setText(ta, v.slice(0, lineStart) + v.slice(lineStart + n), Math.max(lineStart, s - n), Math.max(lineStart, s - n));
  }

  function editor() {
    document.querySelectorAll('.body-composer textarea:not([data-sx-fmt])').forEach(ta => {
      ta.setAttribute('data-sx-fmt', '1');
      const bar = mk('div', 'sx-fmt');
      const btn = (label, title, action, cls) => {
        const b = mk('button', 'sx-fmt-btn' + (cls ? ' ' + cls : ''), label);
        b.type = 'button';
        b.title = title;
        b.addEventListener('mousedown', e => e.preventDefault()); // не терять выделение в поле
        b.addEventListener('click', e => { e.preventDefault(); e.stopPropagation(); action(); });
        bar.append(b);
      };
      btn('Ж', 'Жирный: выделите слова и нажмите (Ctrl+B)', () => toggleBold(ta), 'sx-fmt-bold');
      btn('⇥ Отступ', 'Отступ 5 пробелов (Tab). Убрать — Shift+Tab', () => insertText(ta, INDENT));
      bar.append(mk('span', 'sx-fmt-sep'));
      SYMBOLS.forEach(([ch, title]) => btn(ch, title, () => insertText(ta, ch)));
      const hint = mk('div', 'sx-fmt-hint', 'Выделите слова и нажмите Ж или Ctrl+B — на сайте они станут жирными. Tab — отступ.');
      ta.before(bar);
      ta.after(hint);
      ta.addEventListener('keydown', e => {
        if (e.key === 'Tab' && !e.ctrlKey && !e.altKey && !e.metaKey) {
          e.preventDefault();
          if (e.shiftKey) outdent(ta); else insertText(ta, INDENT);
        } else if ((e.ctrlKey || e.metaKey) && !e.altKey && (e.code === 'KeyB')) {
          e.preventDefault();
          toggleBold(ta);
        }
      });
    });
  }

  function enhance() {
    try {
      // Старая карточка на Яндекс Картах → актуальная
      document.querySelectorAll('a[href*="176685303534"]').forEach(a => { a.href = MAP_REVIEWS; });
      header(); footer(); fab(); home(); about(); mobile(); editor();
    } catch (e) { /* улучшения не должны ломать страницу */ }
  }

  enhance();
  const root = document.getElementById('root') || document.body;
  let queued = false;
  new MutationObserver(() => {
    if (queued) return;
    queued = true;
    setTimeout(() => { queued = false; enhance(); }, 30);
  }).observe(root, { childList: true, subtree: true });
  // Переходы внутри React-приложения
  addEventListener('popstate', () => setTimeout(enhance, 0));
})();

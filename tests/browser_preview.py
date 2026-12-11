"""Offline browser smoke test. Run after npm run build and offline-preview.mjs.
Requires Python Playwright and a local Chromium executable; uses no network.
"""
import os, sys
from pathlib import Path
from playwright.sync_api import sync_playwright, expect
preview=Path(sys.argv[1] if len(sys.argv)>1 else 'formative-offline-preview.html').read_text()
with sync_playwright() as p:
    b=p.chromium.launch(executable_path=os.environ.get('CHROMIUM','/usr/bin/chromium'),headless=True,args=['--no-sandbox'])
    pg=b.new_page(viewport={'width':1440,'height':1000});errors=[];pg.on('pageerror',lambda e:errors.append(str(e)))
    pg.set_content(preview,wait_until='load',timeout=10000);fr=pg.frame_locator('#site')
    expect(fr.locator('#release-heading')).to_have_text('New Releases')
    expect(fr.locator('.carousel-slide[aria-hidden=false] h2')).to_have_text('Fluted Wall Organizer')
    expect(fr.locator('.hero-image-label')).to_have_count(0)
    expect(fr.locator('.carousel-slide[aria-hidden=false] .hero-contact')).to_have_text('Contact Us')
    def check_hero_geometry():
        hero=fr.locator('[data-hero]')
        active=fr.locator('.carousel-slide[aria-hidden=false]')
        image=active.locator('img')
        image.evaluate('(image)=>image.decode()')
        dims=image.evaluate('(image)=>[image.clientWidth,image.clientHeight,image.naturalWidth,image.naturalHeight]')
        box=hero.evaluate('(element)=>[element.clientWidth,element.clientHeight]')
        assert dims[0]==box[0] and abs(dims[1]-box[1])<=1, (dims,box)
        assert abs(box[1]-box[0]*dims[3]/dims[2])<=1, (dims,box)
        link=active.locator('.hero-link')
        contact=active.locator('.hero-contact')
        assert link.evaluate('(e)=>getComputedStyle(e).font')==contact.evaluate('(e)=>getComputedStyle(e).font')
        assert link.evaluate('(e)=>getComputedStyle(e).textDecorationLine')=='none'
        assert link.locator('span').evaluate('(e)=>getComputedStyle(e).textDecorationLine')=='none'
        assert contact.locator('span').evaluate('(e)=>getComputedStyle(e).textDecorationLine')=='none'
        assert link.evaluate('(e)=>getComputedStyle(e).columnGap')=='5px'
        link.hover()
        assert link.locator('span').evaluate('(e)=>getComputedStyle(e).textDecorationLine')=='underline'
        assert contact.locator('span').evaluate('(e)=>getComputedStyle(e).textDecorationLine')=='none'
        contact.hover()
        assert contact.locator('span').evaluate('(e)=>getComputedStyle(e).textDecorationLine')=='underline'
        assert link.locator('span').evaluate('(e)=>getComputedStyle(e).textDecorationLine')=='none'
        assert link.locator('svg').evaluate('(e)=>getComputedStyle(e).textDecorationLine')=='none'
    check_hero_geometry()
    expect(fr.locator('.home-intro h2')).to_have_text('Original andcustom products')
    expect(fr.locator('.home-paths')).to_have_count(0)
    expect(fr.locator('.footer-links a')).to_have_text(['Products','Contact Us','Cart'])
    assert fr.locator('.footer-links').evaluate('(e)=>getComputedStyle(e).flexDirection')=='row'
    fr.locator('[data-hero-next]').click();expect(fr.locator('[data-hero-count]')).to_have_text('02 / 02');expect(fr.locator('.carousel-slide[aria-hidden=false] h2')).to_have_text('Fluted Desktop Organizer')
    check_hero_geometry()
    fr.locator('.footer-links').get_by_role('link',name='Products',exact=True).click();expect(fr.locator('#catalog-count')).to_have_text('2 products')
    fr.locator('input[name=search]').fill('desktop');expect(fr.locator('#catalog-count')).to_have_text('1 product')
    fr.locator('input[name=search]').fill('nothing');expect(fr.locator('#catalog-empty')).to_be_visible()
    fr.locator('#clear-filters').click();expect(fr.locator('#catalog-count')).to_have_text('2 products')
    expect(fr.locator('select[name=color]')).to_have_count(0)
    expect(fr.locator('.catalog-heading')).to_have_count(0)
    expect(fr.locator('.image-caption')).to_have_count(0)
    fr.locator('select[name=category]').select_option('Makeup Organizers');expect(fr.locator('#catalog-count')).to_have_text('1 product')
    fr.locator('#clear-filters').click();fr.locator('select[name=sort]').select_option('price-high');expect(fr.locator('.product-row:visible').first.locator('h2')).to_have_text('Fluted Desktop Organizer')
    fr.locator('select[name=sort]').select_option('price-low');expect(fr.locator('.product-row:visible').first.locator('h2')).to_have_text('Fluted Wall Organizer')
    fr.locator('#clear-filters').click();fr.get_by_role('link',name='Fluted Wall Organizer',exact=True).click()
    expect(fr.locator('.detail-copy h1')).to_have_text('Fluted Wall Organizer')
    expect(fr.locator('#media-caption')).to_have_count(0)
    expect(fr.locator('.config-header')).to_have_count(0)
    expect(fr.locator('.product-details')).to_have_count(0)
    contact=fr.locator('.product-contact');expect(contact).to_have_attribute('href','/contact/')
    assert contact.locator('span').evaluate('(e)=>getComputedStyle(e).textDecorationLine')=='none'
    contact.hover();assert contact.locator('span').evaluate('(e)=>getComputedStyle(e).textDecorationLine')=='underline'
    assert contact.locator('svg').evaluate('(e)=>getComputedStyle(e).textDecorationLine')=='none'
    expect(fr.locator('#configured-price')).to_have_text('$34.95');fr.locator('[data-gallery-next]').click();expect(fr.locator('[data-gallery-count]')).to_have_text('2 / 4');expect(fr.locator('#media-caption')).to_have_count(0);expect(fr.locator('[data-media="1"]')).to_have_attribute('aria-pressed','true')
    fr.locator('label.option-value').filter(has=fr.locator('input[value=sage]')).click();fr.locator('[data-qty="1"]').click();expect(fr.locator('#configured-price')).to_have_text('$75.90')
    fr.get_by_role('button',name='Add to Cart').click();expect(fr.locator('#add-status')).to_contain_text('Added to your cart')
    fr.get_by_role('link',name='View cart',exact=True).click();expect(fr.locator('#cart-subtotal')).to_have_text('$75.90');expect(fr.locator('#checkout-button')).to_be_disabled();expect(fr.locator('#checkout-status')).to_have_text('One or more items are not yet available for purchase.')
    fr.locator('[data-cart-qty]').fill('3');fr.locator('[data-cart-qty]').press('Tab');expect(fr.locator('#cart-subtotal')).to_have_text('$113.85')
    if os.environ.get('CART_SCREENSHOT'):pg.screenshot(path=os.environ['CART_SCREENSHOT'])
    fr.locator('.footer-links').get_by_role('link',name='Contact Us',exact=True).click();expect(fr.locator('#email')).to_have_attribute('required','')
    fr.locator('#method').select_option('text');expect(fr.locator('#phone')).to_have_attribute('required','')
    fr.locator('#name').fill('Preview Test');fr.locator('#phone').fill('555-555-0123');fr.locator('#message').fill('Testing the contact form.')
    fr.get_by_role('button',name='Send message').click();expect(fr.locator('#contact-error')).to_be_visible();expect(fr.locator('[data-error-title]')).to_have_text('Connection error')
    fr.locator('[data-dismiss]').first.click();expect(fr.locator('#contact-error')).to_be_hidden()
    print('OFFLINE PREVIEW: carousel, navigation, search, filters, gallery, variants, quantity, cart persistence, preview lock, contact requirements, offline error: PASS')
    print('Browser errors:',errors);assert not errors;b.close()

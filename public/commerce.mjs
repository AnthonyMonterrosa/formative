export const MAX_QUANTITY=99, MAX_LINES=20;
export const money=cents=>new Intl.NumberFormat('en-US',{style:'currency',currency:'USD'}).format(cents/100);
export const defaultSelection=p=>Object.fromEntries(p.options.map(o=>[o.id,o.values[0].id]));
export const lineKey=(id,selection)=>JSON.stringify([id,Object.entries(selection).sort(([a],[b])=>a.localeCompare(b))]);
export function priceSelection(product,selection){
  if(!selection||typeof selection!=='object'||Array.isArray(selection)||Object.keys(selection).length!==product.options.length) throw new Error('Choose every product option.');
  let cents=product.basePriceCents; const labels=[];
  for(const group of product.options){const value=group.values.find(v=>v.id===selection[group.id]);if(!value)throw new Error(`Invalid ${group.label}.`);cents+=value.priceDeltaCents;labels.push(`${group.label}: ${value.label}`);}
  if(!Number.isSafeInteger(cents)||cents<=0)throw new Error('Invalid price.');
  return {cents,labels};
}
export function validateQuantity(value){if(!Number.isInteger(value)||value<1||value>MAX_QUANTITY)throw new Error('Quantity must be between 1 and 99.');return value;}
export function normalizeCart(raw,products){
  if(!Array.isArray(raw))return [];
  const result=[];
  for(const line of raw){try{const p=products.find(p=>p.id===line.productId);if(!p)continue; priceSelection(p,line.selection);validateQuantity(line.quantity);const key=lineKey(p.id,line.selection);const prior=result.find(x=>x.key===key);if(prior)prior.quantity=Math.min(MAX_QUANTITY,prior.quantity+line.quantity);else if(result.length<MAX_LINES)result.push({key,productId:p.id,selection:{...line.selection},quantity:line.quantity});}catch{}}
  return result;
}
export function cartTotal(cart,products){return cart.reduce((n,l)=>n+priceSelection(products.find(p=>p.id===l.productId),l.selection).cents*l.quantity,0);}
export function addLine(cart,product,selection,quantity){priceSelection(product,selection);validateQuantity(quantity);const key=lineKey(product.id,selection);const existing=cart.find(x=>x.key===key);if(existing){validateQuantity(existing.quantity+quantity);return cart.map(x=>x.key===key?{...x,quantity:x.quantity+quantity}:x);}if(cart.length>=MAX_LINES)throw new Error('Cart has reached its 20-configuration limit.');return [...cart,{key,productId:product.id,selection:{...selection},quantity}];}
export function subtractPurchased(cart,purchased){return cart.map(l=>({...l,quantity:l.quantity-(purchased.find(p=>p.key===l.key)?.quantity||0)})).filter(l=>l.quantity>0);}
export function filterProducts(products,{search='',category='',sort='featured'}={}){
 const tokens=search.trim().toLowerCase().split(/\s+/).filter(Boolean);let results=products.filter(p=>(!category||p.category===category)&&tokens.every(t=>[p.name,p.category,p.summary,p.description].join(' ').toLowerCase().includes(t)));
 if(sort==='price-low')results.sort((a,b)=>a.basePriceCents-b.basePriceCents);if(sort==='price-high')results.sort((a,b)=>b.basePriceCents-a.basePriceCents);if(sort==='name')results.sort((a,b)=>a.name.localeCompare(b.name));return results;
}

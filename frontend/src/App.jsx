import { useEffect, useMemo, useRef, useState } from 'react'
import { AnimatePresence, motion, useReducedMotion } from 'motion/react'
import { Flower2, Plus, LayoutGrid, ShoppingBasket, ChartNoAxesCombined, ArrowUpRight, ArrowDownRight, ChevronRight, X, Pencil, Trash2, Wallet, CalendarDays, Check, ArrowLeft, Store } from 'lucide-react'
import LoadingScreen from './LoadingScreen'
import './App.css'

const today = () => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth()+1).padStart(2,'0')}-${String(d.getDate()).padStart(2,'0')}` }
const monthStart = () => today().slice(0,8)+'01'
const money = n => `${new Intl.NumberFormat('ru-RU', { maximumFractionDigits: 2 }).format(Number(n)||0)} ₴`
const fmtDate = date => date ? new Date(date+'T12:00:00').toLocaleDateString('ru-RU',{day:'numeric',month:'long'}) : ''
const fmtDateTime = (date,time) => `${fmtDate(date)}${time ? ` · ${time.slice(0,5)}` : ''}`
const plural = (n, one, few, many) => { const last=n%10, lastTwo=n%100; return lastTwo>=11 && lastTwo<=14 ? many : last===1 ? one : last>=2 && last<=4 ? few : many }
const statuses = { new:'Новый', work:'В работе', ready:'Готов', done:'Выдан', cancelled:'Отменён' }
const categories = ['Цветы и зелень','Упаковка','Доставка','Топливо','Материалы','Аренда','Реклама','Сервер','Другое']
const deliveryMethods = { pickup:'Самовывоз', taxi:'Такси' }
const packagingFee = 150
const maxOrderAmount = 100000000
const maxOrderTotal = 2 * maxOrderAmount + packagingFee
const emptyOrder = () => ({
  title:'', client:'', phone:'', date:today(), time:'', basePrice:'', cost:'', status:'new', notes:'',
  packaging:false, deliveryMethod:'pickup', taxiFee:'',
})
const emptyBouquet = () => ({title:'',price:'',cost:'',photo:''})
const emptyExpense = () => ({title:'',category:categories[0],amount:'',date:today(),kind:'stock',notes:''})
const headers = () => ({'Content-Type':'application/json','X-Telegram-Init-Data':window.Telegram?.WebApp?.initData || ''})
async function request(path, options={}) { const r=await fetch(path,{...options,headers:headers()}); if(!r.ok){let e; try {e=(await r.json()).error} catch { /* no response body */ } throw new Error(e || 'Не удалось выполнить действие. Попробуйте ещё раз.')}; return r.status===204 ? null : r.json() }

export default function App() {
  const [tab,setTab]=useState('orders'), [data,setData]=useState({orders:[],expenses:[],payments:[],showcase:[]}), [loading,setLoading]=useState(true), [introComplete,setIntroComplete]=useState(false), [error,setError]=useState(''), [modal,setModal]=useState(null), [selected,setSelected]=useState(null), [filter,setFilter]=useState('active'), [from,setFrom]=useState(monthStart), [to,setTo]=useState(today), [saving,setSaving]=useState(false)
  const load=async()=>{const d=await request('/api/data');setData(d)}
  useEffect(()=>{ let current=true; window.Telegram?.WebApp?.ready(); window.Telegram?.WebApp?.expand(); request('/api/data').then(result=>{if(current)setData(result)}).catch(e=>{if(current)setError(e.message)}).finally(()=>{if(current)setLoading(false)}); return ()=>{current=false} },[])
  useEffect(()=>{ const timer=window.setTimeout(()=>setIntroComplete(true),3000); return ()=>window.clearTimeout(timer) },[])
  const paid = id => data.payments.filter(p=>p.orderId===id).reduce((s,p)=>s+Number(p.amount),0)
  const summary=useMemo(()=>{const between=d=>d>=from&&d<=to; const done=data.orders.filter(o=>o.status==='done'&&between(o.date)); const payments=data.payments.filter(p=>between(p.date)); const expenses=data.expenses.filter(e=>between(e.date)); const revenue=done.reduce((s,o)=>s+Number(o.price),0), cost=done.reduce((s,o)=>s+Number(o.cost),0), overhead=expenses.filter(e=>e.kind==='overhead').reduce((s,e)=>s+Number(e.amount),0), received=payments.reduce((s,p)=>s+Number(p.amount),0), spent=expenses.reduce((s,e)=>s+Number(e.amount),0); return {done,revenue,cost,overhead,received,spent,profit:revenue-cost-overhead} },[data,from,to])
  const save=async(path,body)=>{setSaving(true);setError('');try{await request(path,{method:'POST',body:JSON.stringify(body)});await load();setModal(null)}catch(e){setError(e.message)}finally{setSaving(false)}}
  const remove=async(kind,id,question)=>{if(!window.confirm(question))return;setError('');try{await request(`/api/${kind}/${id}`,{method:'DELETE'});await load(); if(kind==='orders'||kind==='showcase')setSelected(null)}catch(e){setError(e.message)}}
  const sell=async id=>{if(saving)return;setSaving(true);setError('');try{await request(`/api/showcase/${id}/sell`,{method:'POST',body:JSON.stringify({date:today()})});setSelected(null);await load()}catch(e){setError(e.message)}finally{setSaving(false)}}
  const active=data.orders.filter(o=>!['done','cancelled'].includes(o.status))
  const shown=data.orders.filter(o=>filter==='all'||(filter==='active'&&!['done','cancelled'].includes(o.status))||(filter==='unpaid'&&o.status!=='cancelled'&&Number(o.price)>paid(o.id))||(filter==='done'&&o.status==='done')).sort((a,b)=>a.date.localeCompare(b.date)||(a.time||'99:99').localeCompare(b.time||'99:99'))
  const openOrder = selected && data.orders.find(o=>o.id===selected)
  const openBouquet = selected && data.showcase.find(b=>b.id===selected)
  const showIntro = loading || !introComplete
  return <>
    <AnimatePresence>{showIntro && <LoadingScreen key="loading"/>}</AnimatePresence>
    {!showIntro && <div className="app-shell">
    <a className="skip-link" href="#main-content">Перейти к содержимому</a>
    <header className="header"><div className="brand"><img className="brand-logo" src="/maison-logo.png" alt="Maison Flowers" /></div><div className="header-tag">ваша цветочная мастерская <span>✳</span></div></header>
    <main id="main-content" tabIndex={-1}>
      <motion.div key={tab} className="view-content" initial={{ opacity: 0 }} animate={{ opacity: 1 }} transition={{ duration: 0.18 }}>
      {error && <div className="error" role="alert">{error}<button onClick={()=>setError('')} aria-label="Закрыть"><X size={16}/></button></div>}
      <>
        {tab==='orders' && !openOrder && <>
          <div className="intro"><div><span className="eyebrow">ВАШ РАБОЧИЙ СТОЛ</span><h1>Добрый день</h1><p>Всё важное для вашей мастерской — здесь.</p></div><div className="intro-art"><Flower2 size={76} strokeWidth={0.8}/></div></div>
          <div className="overview"><div><span>АКТИВНЫЕ ЗАКАЗЫ</span><strong>{active.length}</strong><small>{plural(active.length,'букет в работе','букета в работе','букетов в работе')}</small></div><div className="overview-line"/><div><span>ОЖИДАЕТ ОПЛАТЫ</span><strong>{money(data.orders.filter(o=>o.status!=='cancelled').reduce((s,o)=>s+Math.max(0,Number(o.price)-paid(o.id)),0))}</strong><small>по всем заказам</small></div></div>
          <div className="section-head"><div><span className="eyebrow">ВСЁ ПОД КОНТРОЛЕМ</span><h2>Заказы <span className="count">{data.orders.length}</span></h2></div><button className="add-button" onClick={()=>setModal({type:'order',value:emptyOrder()})}><Plus size={17}/> <span>Новый заказ</span></button></div>
          <div className="filters">{[['active','В работе'],['all','Все'],['unpaid','Не оплачены'],['done','Выданы']].map(([v,l])=><button key={v} className={filter===v?'active':''} aria-pressed={filter===v} onClick={()=>setFilter(v)}>{filter===v&&<motion.span layoutId="filter-pill" className="filter-indicator" transition={{type:'spring',visualDuration:0.24,bounce:0}}/>}<span>{l}</span></button>)}</div>
          {shown.length===0 ? <Empty icon={<Flower2/>} title={data.orders.length===0?'Пока нет заказов':'Нет заказов в этом разделе'} text={data.orders.length===0?'Добавьте первый заказ, чтобы всё было под рукой.':'Выберите другой фильтр или добавьте заказ.'} action="Добавить заказ" onClick={()=>setModal({type:'order',value:emptyOrder()})}/> : <div className="list">{shown.map(o=><button className="order-card" key={o.id} onClick={()=>setSelected(o.id)}><div className="card-flower"><Flower2 size={23}/></div><div className="card-main"><div className="card-top"><strong>{o.title}</strong><b>{money(o.price)}</b></div><div className="card-sub">{fmtDateTime(o.date,o.time)}{o.client?` · ${o.client}`:''}</div><div className="card-bottom"><span className={'status '+o.status}>{statuses[o.status]}</span>{Number(o.price)>paid(o.id)&&o.status!=='cancelled'&&<span className="unpaid">Осталось {money(Number(o.price)-paid(o.id))}</span>}</div></div><ChevronRight className="chevron" size={18}/></button>)}</div>}
        </>}
        {tab==='orders' && openOrder && <OrderDetail order={openOrder} payments={data.payments.filter(p=>p.orderId===openOrder.id)} paid={paid(openOrder.id)} onBack={()=>setSelected(null)} onEdit={()=>setModal({type:'order',value:{...openOrder,taxiFee:openOrder.deliveryMethod==='taxi' ? openOrder.taxiFee : ''}})} onPay={()=>setModal({type:'payment',value:{orderId:openOrder.id,amount:Math.max(0,Number((openOrder.price-paid(openOrder.id)).toFixed(2)))||'',date:today()}})} onDelete={()=>remove('orders',openOrder.id,'Удалить заказ и все его оплаты?')} onDeletePayment={id=>remove('payments',id,'Удалить эту оплату?')}/>}
        {tab==='showcase' && !openBouquet && <><PageHeading eyebrow="ГОТОВЫЕ БУКЕТЫ" title="Витрина" text="Букеты, которые уже готовы к продаже."/><div className="section-head compact"><h2>В наличии <span className="count">{data.showcase.length}</span></h2><button className="add-button" onClick={()=>setModal({type:'bouquet',value:emptyBouquet()})}><Plus size={17}/> Добавить</button></div>{data.showcase.length===0?<Empty icon={<Flower2/>} title="Витрина пока пуста" text="Добавьте готовый букет с фотографией и ценой." action="Добавить букет" onClick={()=>setModal({type:'bouquet',value:emptyBouquet()})}/>:<div className="showcase-grid">{data.showcase.map(b=><button className="bouquet-card" key={b.id} onClick={()=>setSelected(b.id)}><img src={b.photo} alt=""/><span><strong>{b.title}</strong><b>{money(b.price)}</b></span></button>)}</div>}</>}
        {tab==='showcase' && openBouquet && <><button className="back" onClick={()=>setSelected(null)}><ArrowLeft size={17}/> Вся витрина</button><img className="bouquet-detail-photo" src={openBouquet.photo} alt={openBouquet.title}/><div className="detail-heading"><h1>{openBouquet.title}</h1><button className="icon-button" onClick={()=>setModal({type:'bouquet',value:{...openBouquet}})} aria-label="Редактировать"><Pencil size={18}/></button></div><div className="detail-card"><Row label="Цена" value={money(openBouquet.price)}/><Row label="Себестоимость" value={money(openBouquet.cost)}/><Row label="Прибыль от продажи" value={money(Number(openBouquet.price)-Number(openBouquet.cost))}/></div><p className="explanation">При продаже букет исчезнет с витрины, а выручка, себестоимость и полная оплата попадут в аналитику за сегодня.</p><button className="submit" disabled={saving} onClick={()=>sell(openBouquet.id)}><Check size={18}/>{saving?'Сохраняем...':'Продан'}</button><button className="delete-link" onClick={()=>remove('showcase',openBouquet.id,'Удалить букет с витрины без продажи?')}><Trash2 size={16}/> Удалить с витрины</button></>}
        {tab==='expenses' && <><PageHeading eyebrow="ВСЕ РАСХОДЫ В ОДНОМ МЕСТЕ" title="Закупки" text="Цветы, упаковка и расходы мастерской."/><div className="soft-banner"><ShoppingBasket size={23}/><div><span>РАСХОДЫ ЗА ВСЁ ВРЕМЯ</span><strong>{money(data.expenses.reduce((s,e)=>s+Number(e.amount),0))}</strong></div></div><div className="section-head compact"><h2>История расходов <span className="count">{data.expenses.length}</span></h2><button className="add-button" onClick={()=>setModal({type:'expense',value:emptyExpense()})}><Plus size={17}/> <span>Добавить</span></button></div>{data.expenses.length===0?<Empty icon={<ShoppingBasket/>} title="Здесь будут ваши расходы" text="Запишите первую закупку или расход мастерской." action="Добавить расход" onClick={()=>setModal({type:'expense',value:emptyExpense()})}/>:<div className="list">{data.expenses.map(e=><button className="expense-card" key={e.id} onClick={()=>setModal({type:'expense',value:{...e}})}><div className="expense-icon"><ShoppingBasket size={19}/></div><div className="card-main"><div className="card-top"><strong>{e.title}</strong><b>− {money(e.amount)}</b></div><div className="card-sub">{fmtDate(e.date)} · {e.category}</div><span className="expense-kind">{e.kind==='overhead'?'Общий расход':'Закупка для заказов'}</span></div><ChevronRight className="chevron" size={18}/></button>)}</div>}</>}
        {tab==='analytics' && <><PageHeading eyebrow="ЦИФРЫ ВАШЕЙ МАСТЕРСКОЙ" title="Аналитика" text="Понятно о деньгах за любой период."/><div className="period"><CalendarDays size={17}/><label>С <input type="date" value={from} onChange={e=>setFrom(e.target.value)}/></label><span>—</span><label>по <input type="date" value={to} onChange={e=>setTo(e.target.value)}/></label></div>{from>to && <div className="error">Начало периода должно быть раньше окончания.</div>}<div className="profit-card"><div><span>ПРИБЫЛЬ ЗА ПЕРИОД</span><strong>{money(summary.profit)}</strong><small>По выданным заказам и общим расходам</small></div><div className="profit-icon"><ArrowUpRight size={23}/></div></div><div className="metrics"><Metric label="Выручка" value={money(summary.revenue)} detail={`${summary.done.length} ${plural(summary.done.length,'выданный заказ','выданных заказа','выданных заказов')}`} icon={<ArrowUpRight size={17}/>}/><Metric label="Себестоимость" value={money(summary.cost)} detail="выданных заказов" icon={<Flower2 size={17}/>}/><Metric label="Общие расходы" value={money(summary.overhead)} detail="аренда, реклама и др." icon={<ArrowDownRight size={17}/>}/><Metric label="Средний чек" value={money(summary.done.length?summary.revenue/summary.done.length:0)} detail="по выданным заказам" icon={<Wallet size={17}/>}/></div><div className="section-head compact"><div><span className="eyebrow">ФАКТИЧЕСКИЕ ОПЛАТЫ</span><h2>Движение денег</h2></div></div><div className="cash-card"><div><span>Получено от клиентов</span><strong className="positive">+ {money(summary.received)}</strong></div><div><span>Потрачено</span><strong>− {money(summary.spent)}</strong></div><div className="cash-total"><span>Осталось за период</span><strong>{money(summary.received-summary.spent)}</strong></div></div><p className="explanation">Прибыль = выручка выданных заказов − их себестоимость − общие расходы. Закупки для заказов учитываются в движении денег; их стоимость внесите в себестоимость букета, чтобы не считать дважды.</p></>}
      </>
      </motion.div>
    </main>
    <nav className="bottom-nav" aria-label="Разделы">{[['orders',LayoutGrid,'Заказы'],['showcase',Store,'Витрина'],['expenses',ShoppingBasket,'Закупки'],['analytics',ChartNoAxesCombined,'Аналитика']].map(([id,Icon,label])=><motion.button key={id} className={tab===id?'active':''} aria-current={tab===id?'page':undefined} whileTap={{scale:0.97}} onClick={()=>{setTab(id);setSelected(null);setError('')}}>{tab===id&&<motion.span layoutId="nav-indicator" className="nav-indicator" transition={{type:'spring',visualDuration:0.27,bounce:0}}/>}<Icon size={20}/><span className="nav-label">{label}</span></motion.button>)}</nav>
    <AnimatePresence>{modal && <Modal key={modal.type} modal={modal} setModal={setModal} save={save} saving={saving} remove={remove} error={error}/>}</AnimatePresence>
    </div>}
  </>
}
function PageHeading({eyebrow,title,text}) { return <div className="page-heading"><span className="eyebrow">{eyebrow}</span><h1>{title}</h1><p>{text}</p></div> }
function Empty({icon,title,text,action,onClick}) { return <div className="empty"><div className="empty-icon">{icon}</div><h3>{title}</h3><p>{text}</p><button onClick={onClick}><Plus size={16}/>{action}</button></div> }
function Metric({label,value,detail,icon}) { return <div className="metric"><div className="metric-top"><span>{label}</span>{icon}</div><strong>{value}</strong><small>{detail}</small></div> }
function OrderDetail({order:o,payments,paid,onBack,onEdit,onPay,onDelete,onDeletePayment}) {
  return <>
    <button className="back" onClick={onBack}><ArrowLeft size={17}/> Все заказы</button>
    <div className="detail-heading"><div><span className="eyebrow">КАРТОЧКА ЗАКАЗА</span><h1>{o.title}</h1><span className={'status '+o.status}>{statuses[o.status]}</span></div><button className="icon-button" onClick={onEdit} aria-label="Редактировать"><Pencil size={18}/></button></div>
    <div className="detail-card">
      <Row label="Дата выдачи" value={fmtDateTime(o.date,o.time)}/>
      {o.client&&<Row label="Клиент" value={o.client}/>}
      {o.phone&&<Row label="Контакт" value={o.phone}/>}
      {(o.packaging || o.deliveryMethod==='taxi')&&<Row label="Стоимость без дополнений" value={money(o.basePrice)}/>}
      {o.packaging&&<Row label="Упаковка" value={money(o.packagingFee)}/>}
      {o.deliveryMethod&&<Row label="Способ получения" value={deliveryMethods[o.deliveryMethod]}/>}
      {o.deliveryMethod==='taxi'&&<Row label="Такси к оплате" value={money(o.taxiFee)}/>}
      <Row label="Итого к оплате" value={money(o.price)}/>
      <Row label="Себестоимость" value={money(o.cost)}/>
      <Row label="Прибыль по заказу" value={money(Number(o.price)-Number(o.cost))}/>
      {o.notes&&<Row label="Заметка" value={o.notes}/>}
    </div>
    <div className="section-head compact"><div><h2>Оплаты</h2><p className="subtext">Получено {money(paid)} из {money(o.price)}</p></div><button className="add-button" onClick={onPay}><Plus size={17}/> Добавить</button></div>
    {payments.length ? <div className="detail-card">{payments.map(p=><div className="payment-row" key={p.id}><div><strong>{money(p.amount)}</strong><small>{fmtDate(p.date)}</small></div><button className="icon-button subtle" onClick={()=>onDeletePayment(p.id)} aria-label="Удалить оплату"><Trash2 size={16}/></button></div>)}</div> : <p className="subtext payment-empty">Оплат пока нет. Добавьте предоплату или полную оплату.</p>}
    <button className="delete-link" onClick={onDelete}><Trash2 size={16}/> Удалить заказ</button>
  </>
}
function Row({label,value}) {return <div className="row"><span>{label}</span><strong>{value}</strong></div>}
function Modal({modal,setModal,save,saving,remove,error}) {
  const {type,value:v}=modal; const update=(key,val)=>setModal({...modal,value:{...v,[key]:val}}); const close=()=>setModal(null)
  const updateCategory=category=>{
    const value={...v,category}
    if(category==='Сервер') Object.assign(value,{title:'Оплата сервера',amount:'250',date:today(),kind:'overhead'})
    if(category==='Топливо') value.kind='overhead'
    setModal({...modal,value})
  }
  const [photoError,setPhotoError]=useState(''), [photoLoading,setPhotoLoading]=useState(false)
  const dialogRef=useRef(null)
  const reduceMotion=useReducedMotion()
  useEffect(()=>{
    const previous=document.activeElement
    const dialog=dialogRef.current
    const originalOverflow=document.body.style.overflow
    document.body.style.overflow='hidden'
    dialog?.focus({preventScroll:true})
    const onKeyDown=event=>{
      if(event.key==='Escape'){event.preventDefault();setModal(null);return}
      if(event.key!=='Tab'||!dialog)return
      const controls=[...dialog.querySelectorAll('button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [href], [tabindex]:not([tabindex="-1"])')]
      if(!controls.length){event.preventDefault();return}
      const first=controls[0], last=controls[controls.length-1]
      if(event.shiftKey&&(document.activeElement===first||document.activeElement===dialog)){event.preventDefault();last.focus()}
      else if(!event.shiftKey&&document.activeElement===last){event.preventDefault();first.focus()}
    }
    document.addEventListener('keydown',onKeyDown)
    return ()=>{document.removeEventListener('keydown',onKeyDown);document.body.style.overflow=originalOverflow;previous?.focus?.({preventScroll:true})}
  },[setModal])
  const choosePhoto=e=>{
    const file=e.target.files?.[0]; if(!file)return
    setPhotoError('')
    if(!file.type.startsWith('image/')||file.size>15*1024*1024){setPhotoError('Выберите фотографию размером до 15 МБ.');e.target.value='';return}
    setPhotoLoading(true); const url=URL.createObjectURL(file); const image=new Image()
    image.onload=()=>{try{const scale=Math.min(1,1200/Math.max(image.width,image.height));const canvas=document.createElement('canvas');canvas.width=Math.max(1,Math.round(image.width*scale));canvas.height=Math.max(1,Math.round(image.height*scale));const context=canvas.getContext('2d');context.fillStyle='#fff';context.fillRect(0,0,canvas.width,canvas.height);context.drawImage(image,0,0,canvas.width,canvas.height);const photo=canvas.toDataURL('image/jpeg',0.8);setModal(current=>current?.type==='bouquet'?{...current,value:{...current.value,photo}}:current)}catch{setPhotoError('Не удалось обработать фотографию. Выберите другую.')}finally{URL.revokeObjectURL(url);setPhotoLoading(false)}}
    image.onerror=()=>{URL.revokeObjectURL(url);setPhotoLoading(false);setPhotoError('Не удалось открыть фотографию. Выберите другую.')}; image.src=url
  }
  const basePrice = v.basePrice ?? v.price ?? ''
  const taxi = v.deliveryMethod==='taxi'
  const total = Number(basePrice) + (v.packaging ? packagingFee : 0) + (taxi ? Number(v.taxiFee) : 0)
  const submit=e=>{
    e.preventDefault()
    const value={...v}
    if(type==='order') {
      value.time=v.time||null
      value.basePrice=Number(basePrice)
      delete value.price
      value.taxiFee=taxi ? Number(v.taxiFee) : null
    }
    for(const key of ['price','cost','amount']) {
      if(key in value) value[key]=Number(value[key]||0)
    }
    save(`/api/${type==='order'?'orders':type==='expense'?'expenses':type==='bouquet'?'showcase':'payments'}`,value)
  }
  const heading=type==='order'?(v.id?'Редактировать заказ':'Новый заказ'):type==='expense'?(v.id?'Редактировать расход':'Новый расход'):type==='bouquet'?(v.id?'Редактировать букет':'Новый букет'):'Добавить оплату'
  return <motion.div className="overlay" initial={{opacity:0}} animate={{opacity:1}} exit={{opacity:0}} transition={{duration:0.18}} onMouseDown={e=>{if(e.target===e.currentTarget)close()}}><motion.div ref={dialogRef} tabIndex={-1} className="modal" role="dialog" aria-modal="true" aria-label={heading} initial={{y:24,opacity:0}} animate={{y:0,opacity:1}} exit={{y:reduceMotion?0:12,opacity:0}} transition={{duration:0.25,ease:[0.16,1,0.3,1]}}><div className="modal-head"><div><span className="eyebrow">MAISON FLOWERS</span><h2>{heading}</h2></div><button className="icon-button" onClick={close} aria-label="Закрыть"><X size={19}/></button></div><form onSubmit={submit}>
    {type==='order'&&<>
      <Field label="Название заказа *"><input required maxLength="200" placeholder="Например, букет из пионов" value={v.title} onChange={e=>update('title',e.target.value)}/></Field>
      <div className="form-grid">
        <Field label="Клиент"><input maxLength="200" placeholder="Имя" value={v.client} onChange={e=>update('client',e.target.value)}/></Field>
        <Field label="Контакт"><input maxLength="100" placeholder="Телефон или @username" value={v.phone} onChange={e=>update('phone',e.target.value)}/></Field>
      </div>
      <div className="form-grid form-grid-date">
        <Field label="Дата выдачи *"><input type="date" required value={v.date} onChange={e=>update('date',e.target.value)}/></Field>
        <Field label="Время выдачи"><input type="time" value={v.time||''} onChange={e=>update('time',e.target.value)}/></Field>
      </div>
      <p className="field-hint">Время по Киеву. За 2 часа бот напомнит об активном заказе.</p>
      <div className="form-grid form-grid-date"><Field label="Статус"><select value={v.status} onChange={e=>update('status',e.target.value)}>{Object.entries(statuses).map(([id,label])=><option key={id} value={id}>{label}</option>)}</select></Field></div>
      <p className="field-hint">Для выданного заказа укажите фактическую дату выдачи: по ней рассчитывается прибыль за период.</p>
      <div className="form-grid">
        <Field label="Цена без дополнений, ₴ *"><input type="number" required min="0" max={maxOrderAmount} step="0.01" placeholder="0" value={basePrice} onChange={e=>update('basePrice',e.target.value)}/></Field>
        <Field label="Себестоимость, ₴"><input type="number" min="0" max={maxOrderAmount} step="0.01" placeholder="0" value={v.cost} onChange={e=>update('cost',e.target.value)}/></Field>
      </div>
      <p className="field-hint">Себестоимость — цветы, упаковка и другие прямые расходы на этот заказ.</p>
      <button type="button" className="packaging-button" aria-pressed={Boolean(v.packaging)} onClick={()=>update('packaging',!v.packaging)}>
        <span>{v.packaging ? <Check size={17} aria-hidden="true"/> : <Plus size={17} aria-hidden="true"/>} Упаковка</span>
        <strong>+{money(packagingFee)}</strong>
      </button>
      <Field label="Способ получения">
        <select value={v.deliveryMethod||''} onChange={e=>update('deliveryMethod',e.target.value)}>
          {!v.deliveryMethod&&<option value="" disabled>Не указан</option>}
          {Object.entries(deliveryMethods).map(([id,label])=><option key={id} value={id}>{label}</option>)}
        </select>
      </Field>
      {taxi&&<Field label="Такси к оплате клиентом, ₴ *"><input type="number" required min="0" max={maxOrderAmount} step="0.01" placeholder="0" value={v.taxiFee??''} onChange={e=>update('taxiFee',e.target.value)}/></Field>}
      <output className="order-total"><span>Итого к оплате</span><strong>{money(total)}</strong></output>
      <Field label="Заметка"><textarea maxLength="2000" placeholder="Пожелания, адрес или детали" value={v.notes} onChange={e=>update('notes',e.target.value)}/></Field>
    </>}
    {type==='bouquet'&&<><Field label="Название букета *"><input required maxLength="200" placeholder="Например, нежные пионы" value={v.title} onChange={e=>update('title',e.target.value)}/></Field><Field label="Фотография *"><input type="file" accept="image/*" disabled={photoLoading} required={!v.photo} onChange={choosePhoto}/></Field>{v.photo&&<img className="photo-preview" src={v.photo} alt="Предпросмотр букета"/>}{photoLoading&&<p className="field-hint">Обрабатываем фотографию...</p>}{photoError&&<p className="modal-error">{photoError}</p>}<div className="form-grid"><Field label="Цена, ₴ *"><input type="number" required min="0.01" max="100000000" step="0.01" value={v.price} onChange={e=>update('price',e.target.value)}/></Field><Field label="Себестоимость, ₴ *"><input type="number" required min="0" max="100000000" step="0.01" value={v.cost} onChange={e=>update('cost',e.target.value)}/></Field></div></>}
    {type==='expense'&&<><Field label="На что потратили *"><input required maxLength="200" placeholder="Например, розы и зелень" value={v.title} onChange={e=>update('title',e.target.value)}/></Field><div className="form-grid form-grid-date"><Field label="Сумма, ₴ *"><input type="number" required min="0.01" max="100000000" step="0.01" placeholder="0" value={v.amount} onChange={e=>update('amount',e.target.value)}/></Field><Field label="Дата *"><input type="date" required value={v.date} onChange={e=>update('date',e.target.value)}/></Field></div><Field label="Категория"><select value={v.category} onChange={e=>updateCategory(e.target.value)}>{categories.map(c=><option key={c}>{c}</option>)}</select></Field><Field label="Как учитывать"><select value={v.kind} onChange={e=>update('kind',e.target.value)}><option value="stock">Закупка для заказов</option><option value="overhead">Общий расход мастерской</option></select></Field><p className="field-hint">Закупки для заказов отражаются в движении денег. Аренда, реклама и другие общие расходы также уменьшают прибыль.</p><Field label="Заметка"><textarea maxLength="2000" placeholder="Необязательно" value={v.notes} onChange={e=>update('notes',e.target.value)}/></Field></>}
    {type==='payment'&&<><p className="form-description">Запишите предоплату или полную оплату от клиента.</p><Field label="Сумма, ₴ *"><input type="number" required min="0.01" max={maxOrderTotal} step="0.01" value={v.amount} onChange={e=>update('amount',e.target.value)}/></Field><Field label="Дата оплаты *"><input type="date" required value={v.date} onChange={e=>update('date',e.target.value)}/></Field></>}
    {error&&<p className="modal-error">{error}</p>}<button className="submit" disabled={saving||photoLoading||(type==='bouquet'&&!v.photo)} type="submit"><Check size={18}/>{saving?'Сохраняем...':'Сохранить'}</button>{type==='expense'&&v.id&&<button type="button" className="delete-link modal-delete" onClick={async()=>{await remove('expenses',v.id,'Удалить этот расход?');close()}}><Trash2 size={16}/> Удалить расход</button>}</form></motion.div></motion.div>
}
function Field({label,children}) {return <label className="field"><span>{label}</span>{children}</label>}

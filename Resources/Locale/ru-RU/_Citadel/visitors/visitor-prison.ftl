### Посетители под стражей: монитор камеры, заключённые, побеги

ent-PrisonMonitor = монитор камеры
    .desc = Показывает, кто сидит в камере или в пермабриге. Связывается с маяком этого места мультитулом.
ent-VisitorBeaconCell = [СБ] [Камера] маяк
    .desc = Отмечает камеру или карцер. Мультитул связывает его с монитором камеры.
ent-VisitorBeaconPermaBrig = [СБ] [Пермабриг] маяк
    .desc = Отмечает пермабриг. Территория тянется до дверей с доступом СБ и турникетов.
station-beacon-cell = Камера

prison-monitor-title = Монитор камеры
prison-monitor-tab-info = Инфо
prison-monitor-tab-prisoners = Заключённые: { $count }
prison-monitor-back = Назад
prison-monitor-empty = Заключённых нет.
prison-monitor-cell = Камера под наблюдением.
prison-monitor-perma = Пермабриг под наблюдением.
prison-monitor-beacon = Маяк: { $beacon }
prison-monitor-places = Мест: { $beds }, занято: { $count }
prison-monitor-tiles = Клеток: { $tiles }
prison-monitor-money = Накоплено: { $amount } кр.
prison-monitor-income = Сейчас около { $amount } кр. за 5 минут
prison-monitor-withdraw = Забрать
prison-monitor-rescan = Принять стены заново
prison-monitor-rescan-hint = Нажмите после перестройки, чтобы новые границы не считались брешью.
prison-monitor-denied = Нет доступа.

prison-monitor-unlinked = Маяк не связан. Примените мультитул к маяку, а затем к монитору.
prison-monitor-need-purpose = На связанном маяке назначение не «камера» и не «пермабриг».
prison-monitor-no-grid = Маяк стоит вне станции.
prison-monitor-blocked = Клетка маяка занята стеной или дверью.
prison-monitor-too-large = Помещение не замкнуто или слишком большое.
prison-monitor-beacon-ready = Маяк выбран. Теперь примените мультитул к монитору камеры.
prison-monitor-pick-beacon = Сначала примените мультитул к маяку с назначением «камера» или «пермабриг».
prison-monitor-linked = Монитор связан с маяком.

prison-monitor-breach = Брешь! Границы помещения нарушены.
prison-monitor-hazard = Опасность! Внутри пожар или нет воздуха.

prison-monitor-left = осталось { $time }
prison-monitor-served = срок вышел
prison-monitor-life = до конца смены
prison-monitor-no-term = срок не указан
prison-monitor-fugitive = в бегах
prison-monitor-crime = Статья: { $crime }

prison-alarm-breach-perma = Брешь в пермабриге!
prison-alarm-breach-cell = Брешь в камере!
prison-alarm-escape-perma = Побег из пермабрига: { $name }.
prison-alarm-escape-cell = Побег из камеры: { $name }.

prison-radio-1 = Это { $name }. Мой срок вышел, выпустите меня из камеры.
prison-radio-2 = Приём, говорит { $name }. Я сижу сверх срока. Откройте камеру.
prison-radio-3 = { $name } на связи. Время на карте кончилось, а дверь закрыта. Есть кто из охраны?

visitor-say-arrested-1 = Эй, за что?!
visitor-say-arrested-2 = Это какая-то ошибка!
visitor-say-arrested-3 = Полегче с наручниками, больно же.
visitor-say-arrested-4 = Хорошо, хорошо. Я иду.
visitor-say-arrested-aggressive-1 = Ты об этом пожалеешь.
visitor-say-arrested-aggressive-2 = Сними их, и поговорим иначе.
visitor-say-arrested-shy-1 = Я ничего не сделал{ $a }...

visitor-say-jail-cell-1 = Ну вот, приехали. И сколько мне тут сидеть?
visitor-say-jail-cell-2 = Отличный отпуск, ничего не скажешь.
visitor-say-jail-cell-3 = Хоть койка есть.
visitor-say-jail-cell-4 = Я буду жаловаться. Потом.
visitor-say-jail-cell-aggressive-1 = Только выйду отсюда...

visitor-say-jail-perma-1 = До конца смены? Вы серьёзно?
visitor-say-jail-perma-2 = Значит, теперь я живу здесь.
visitor-say-jail-perma-3 = Надо узнать, чем тут кормят.
visitor-say-jail-perma-aggressive-1 = Это мы ещё посмотрим, кто кого.

visitor-say-jail-caught-1 = Ладно. Почти получилось.
visitor-say-jail-caught-2 = Опять сюда...
visitor-say-jail-caught-3 = Стены как будто стали толще.

visitor-say-jail-served-1 = Время вышло. Я на свободе!
visitor-say-jail-served-2 = Карта говорит, что мой срок кончился.

visitor-say-jail-release-1 = Мой срок вышел! Откройте!
visitor-say-jail-release-2 = Эй, вы! Выпустите меня, время вышло!
visitor-say-jail-release-3 = Посмотрите на карту! Я уже не заключённый!
visitor-say-jail-release-4 = Вы не могли бы позвать охрану? Меня забыли выпустить.
visitor-say-jail-release-aggressive-1 = Открывай, или я сам{ $a } открою!
visitor-say-jail-release-shy-1 = Простите... можно мне уже выйти?

visitor-say-jail-anyone-1 = Есть тут кто-нибудь?! Срок вышел!
visitor-say-jail-anyone-2 = Ау! Про меня забыли!
visitor-say-jail-anyone-3 = Охрана! Открывайте!

visitor-say-jail-freed-1 = Свежий воздух. Ну, почти.
visitor-say-jail-freed-2 = Наконец-то.
visitor-say-jail-freed-3 = Больше я сюда ни ногой.

visitor-say-jail-run-1 = Бежим!
visitor-say-jail-run-2 = Только бы никто не заметил...
visitor-say-jail-run-3 = Теперь главное – добраться до шаттла.

visitor-say-jail-lock-failed-1 = Не поддаётся...
visitor-say-jail-lock-failed-2 = Почти. Ещё немного.
visitor-say-jail-lock-failed-3 = Да кто придумал такие замки?

visitor-say-jail-breach-1 = Там дыра! Это наш шанс!
visitor-say-jail-breach-2 = Стены больше нет. Пора отсюда.
visitor-say-jail-hazard-1 = Мы тут умрём! Откройте!
visitor-say-jail-hazard-2 = Выпустите нас, здесь нечем дышать!

visitor-say-jail-1 = Интересно, который час.
visitor-say-jail-2 = Я уже выучил{ $a } каждую трещину в этой стене.
visitor-say-jail-3 = Зря я сюда прилетел{ $a }.
visitor-say-jail-4 = Сосед храпит. Или это вентиляция.
visitor-say-jail-5 = Роба колется.
visitor-say-jail-6 = Дома мне никто не поверит.
visitor-say-jail-7 = Охрана вообще сюда заглядывает?
visitor-say-jail-8 = Кормят тут хуже, чем на шаттле.
visitor-say-jail-aggressive-1 = Чего смотришь?
visitor-say-jail-shy-1 = Лучше я посижу в углу.

visitor-gesture-jail-idle-1 = меряет камеру шагами.
visitor-gesture-jail-idle-2 = царапает на стене ещё одну чёрточку.
visitor-gesture-jail-idle-3 = прислушивается к шагам за дверью.
visitor-gesture-jail-idle-4 = одёргивает тюремную робу.
visitor-gesture-jail-lock-1 = ковыряется в замке.
visitor-gesture-jail-lock-2 = пытается отжать дверь.
visitor-gesture-jail-lock-3 = дёргает дверь и оглядывается.

visitor-gesture-garden-harvest-1 = собирает урожай.
visitor-gesture-garden-harvest-2 = осторожно срывает созревшие плоды.
visitor-gesture-garden-clear-1 = выдёргивает засохшее растение.
visitor-gesture-garden-weed-1 = выпалывает сорняки.
visitor-gesture-garden-weed-2 = рвёт сорняки руками.
visitor-gesture-garden-water-1 = поливает грядку.
visitor-gesture-garden-plant-1 = делает ямку и сажает семена.
visitor-gesture-garden-plant-2 = высыпает семена в грунт и присыпает сверху.

visitor-gesture-cook-fridge-1 = заглядывает, что есть съестного.
visitor-gesture-cook-wait-1 = ждёт, пока еда приготовится.
visitor-gesture-cook-wait-2 = принюхивается.
visitor-gesture-cook-wait-3 = заглядывает в окошко микроволновки.

visitor-mood-arrested-1 = На меня надели наручники. Как думаете, весело мне?
visitor-mood-jailed-1 = Сижу под замком. Настроение соответствующее.
visitor-mood-jailed-2 = Меня заперли, вот как у меня дела.
visitor-mood-crowded-1 = Нас тут больше, чем коек. Невыносимо.
visitor-mood-jail-hungry-1 = Меня тут морят голодом.
visitor-mood-overdue-1 = Мой срок вышел, а меня не выпускают!
visitor-mood-freed-1 = Я на свободе. Остальное неважно.
visitor-mood-gardened-1 = Повозил{ $sya } с грядками. Успокаивает.
visitor-mood-cooked-1 = Приготовил{ $a } кое-что своими руками. Приятно.

visitor-review-arrested = На меня надели наручники.
visitor-review-jailed = Меня держали в здешней тюрьме.
visitor-review-crowded = В камере не хватало коек.
visitor-review-jail-hungry = Заключённых здесь не кормят.
visitor-review-overdue = Меня держали дольше срока!
visitor-review-freed = Зато выпустили честно.
visitor-review-gardened = Мне понравилось возиться с грядками.
visitor-review-cooked = На здешней кухне можно готовить самому.

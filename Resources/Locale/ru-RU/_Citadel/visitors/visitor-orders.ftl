ent-VisitorOrderMonitor = монитор заказов
    .desc = Здесь посетители заказывают еду и напитки. Заказы появляются на мониторах повара и бармена.
ent-CookOrderMonitor = монитор повара
    .desc = Показывает все блюда, которые заказали посетители станции. Печатает рецепты.
ent-BartenderOrderMonitor = монитор бармена
    .desc = Показывает все напитки, которые заказали посетители станции. Печатает рецепты.

visitor-order-title-dishes = Монитор повара
visitor-order-title-drinks = Монитор бармена
visitor-order-none = Заказов нет
visitor-order-count = Заказов: { $count }
visitor-order-customer = Заказчик: { $name }
visitor-order-price = Оплата: { $price } кр.
visitor-order-time = Ждёт ещё { $time }
visitor-order-print = Напечатать рецепт


visitor-order-recipe-name = рецепт: { $item }
visitor-order-recipe-title = [head=2]{ $item }[/head]
visitor-order-recipe-ingredients = [bold]Ингредиенты[/bold]
visitor-order-recipe-solid = [bullet/]{ $name }: { $amount } шт.
visitor-order-recipe-reagent = [bullet/]{ $name }: { $amount } ед.
visitor-order-recipe-catalyst = [bullet/]{ $name }: { $amount } ед., не расходуется
visitor-order-recipe-cook = Сложите всё в микроволновку и готовьте { $time } сек.
visitor-order-recipe-mix = Смешайте всё в одной ёмкости.
visitor-order-recipe-step = Налейте всё в одну ёмкость. Способ: { $step }.
visitor-order-recipe-min-temp = Температура смеси не ниже { $temp } К.
visitor-order-recipe-max-temp = Температура смеси не выше { $temp } К.
visitor-order-recipe-output = Выход: { $amount } ед.
visitor-order-recipe-glass = Подавайте в стакане.
